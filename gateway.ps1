param([ValidateSet('inspect','run','recover','repair')][string]$Action='inspect',[Parameter(Mandatory=$true)][string]$RequestFile)
$ErrorActionPreference='Stop'
$appRoot=$PSScriptRoot
[void][Reflection.Assembly]::LoadFrom((Join-Path $appRoot 'x2switch.exe'))
. (Join-Path $appRoot 'tethering.ps1')
. (Join-Path $appRoot 'gateway-health.ps1')
. (Join-Path $appRoot 'session-recovery.ps1')
$session=[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($RequestFile))
$statusFile=Join-Path $session 'status.json'
$backupFile=Join-Path $session 'backup.json'
$logFile=Join-Path $session 'events.jsonl'
function Save($path,$value){[X2Switch.Json]::Save($path,[X2Switch.Json]::Read(($value | ConvertTo-Json -Depth 30 -Compress)))}
function Event($text){[IO.File]::AppendAllText($logFile,([X2Switch.Json]::Write(@{time=(Get-Date).ToString('o');message=$text})+"`n"),[Text.UTF8Encoding]::new($false))}
function Status($phase,$message,$extra=@{}){$s=@{phase=$phase;message=$message;updated=(Get-Date).ToString('o');workerPid=$PID};foreach($k in $extra.Keys){$s[$k]=$extra[$k]};Save $statusFile $s}
function Adapters {
 $physical=@(Get-CimInstance Win32_NetworkAdapter | Where-Object {$_.PhysicalAdapter -and $_.PNPDeviceID -match '^(USB|PCI)\\' -and $_.GUID})
 $wireless=[X2Switch.NativeWifi]::WirelessJson() | ConvertFrom-Json
 @($physical | ForEach-Object {
  $p=$_;$n=Get-NetAdapter -IncludeHidden | Where-Object {[guid]$_.InterfaceGuid -eq [guid]$p.GUID -and $_.Status -ne 'Not Present'} | Select-Object -First 1
  if($n){$ip=Get-NetIPConfiguration -InterfaceIndex $n.ifIndex -ErrorAction SilentlyContinue;$w=$wireless | Where-Object {[guid]$_.Guid -eq [guid]$p.GUID};$mobile=@{Supported=$false;Bands=@()};if($w){try{$mobile=MobileCapabilities ([guid]$p.GUID)}catch{$mobile.Error=$_.Exception.Message}};$key=([guid]$p.GUID).ToString()+'|'+$n.DriverVersion+'|'+[Environment]::OSVersion.Version.Build;$cache=Join-Path $env:LOCALAPPDATA 'x2switch\compatibility.json';if(Test-Path -LiteralPath $cache){try{$known=[X2Switch.Json]::Read([IO.File]::ReadAllText($cache));if($known.ContainsKey($key)){$mobile.KnownBindingFailure=[bool]$known[$key].MobileBindingFailure}}catch{}};[pscustomobject]@{Guid=([guid]$p.GUID).ToString();Name=$n.Name;Description=$n.InterfaceDescription;DriverVersion=$n.DriverVersion;Index=$n.ifIndex;Status=$n.Status.ToString();Pnp=$p.PNPDeviceID;Wireless=([bool]$w);Hosted=if($w){$w.Hosted}else{$false};Mobile=$mobile;IPv4=@($ip.IPv4Address.IPAddress);Gateway=@($ip.IPv4DefaultGateway.NextHop)}}
 })
}
function Connections {
 @($script:share.EnumEveryConnection() | ForEach-Object {$p=$script:share.NetConnectionProps.Invoke($_);$c=$script:share.INetSharingConfigurationForINetConnection.Invoke($_);[pscustomobject]@{Name=$p.Name;Guid=([guid]$p.Guid).ToString();Config=$c;Enabled=$c.SharingEnabled;Type=if($c.SharingEnabled){$c.SharingConnectionType}else{$null}}})
}
function InterfaceSnapshot($adapter){@{Guid=([guid]$adapter.InterfaceGuid).ToString();IPv4=@(Get-NetIPAddress -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4 | Select-Object IPAddress,PrefixLength);IP=@(Get-NetIPInterface -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4 | Select-Object @{n='Dhcp';e={$_.Dhcp.ToString()}},@{n='Forwarding';e={$_.Forwarding.ToString()}});DNS=@((Get-DnsClientServerAddress -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4).ServerAddresses)}}
function Restore($backup){
 $errors=@();$notes=@();$share=New-Object -ComObject HNetCfg.HNetShare;$script:share=$share
 foreach($c in (Connections)){
  if($c.Guid -in (@($backup.PublicGuid,$backup.PrivateGuid)+@($backup.OwnedSharingGuids)) -and $c.Enabled){try{Invoke-IcsChange $c 'Disable'}catch{$errors+=@('ICS: '+$_.Exception.Message)}}
 }
 foreach($old in @($backup.Interfaces)){
  try{$a=Get-NetAdapter -IncludeHidden | Where-Object {[guid]$_.InterfaceGuid -eq [guid]$old.Guid};if($a){$now=Get-NetIPInterface -InterfaceIndex $a.ifIndex -AddressFamily IPv4;if($now.Dhcp.ToString() -ne $old.IP[0].Dhcp -or $now.Forwarding.ToString() -ne $old.IP[0].Forwarding){Set-NetIPInterface -InterfaceIndex $a.ifIndex -AddressFamily IPv4 -Dhcp $old.IP[0].Dhcp -Forwarding $old.IP[0].Forwarding};$dns=Get-DnsClientServerAddress -InterfaceIndex $a.ifIndex -AddressFamily IPv4;if(($dns.ServerAddresses -join ',') -ne ($old.DNS -join ',')){if(@($old.DNS).Count){$dns | Set-DnsClientServerAddress -ServerAddresses $old.DNS}else{$dns | Set-DnsClientServerAddress -ResetServerAddresses}}}}catch{$errors+=@('Interface: '+$_.Exception.Message)}
 }
 if($backup.HotspotOwned -and $backup.Engine -eq 'mobile'){
  try{$mobile=MobileManager ([guid]$backup.PhysicalHotspotGuid) ([guid]$backup.PublicGuid);if($mobile.GetCurrentAccessPointConfiguration().Ssid -eq $backup.AppliedSsid){MobileStop $mobile;MobileRestore $mobile $backup.MobileProtected}else{$notes+=@('Mobile hotspot changed outside x2switch; left unchanged.')}}catch{$errors+=@('Mobile hotspot: '+$_.Exception.Message)}
 }
 if($backup.HotspotOwned -and $backup.Engine -ne 'mobile'){
  $h=[IntPtr]::Zero
  try{$h=[X2Switch.NativeWifi]::Open();if([X2Switch.NativeWifi]::SSID() -eq $backup.AppliedSsid){[X2Switch.NativeWifi]::Stop($h);[X2Switch.NativeWifi]::Restore($h,$backup.HotspotProtected)}else{$notes+=@('Hotspot settings changed outside x2switch; left unchanged.')}}catch{$errors+=@('Hotspot: '+$_.Exception.Message)}finally{if($h -ne [IntPtr]::Zero){[X2Switch.NativeWifi]::Close($h)}}
 }
 try{
  $current=[X2Switch.MihomoClient]::Get('/configs');$patch=@{}
  if($current.mode -eq 'global'){$patch['mode']=$backup.Policy.mode}else{$notes+=@('Proxy mode changed outside x2switch; left unchanged.')}
  if($current.'interface-name' -eq $backup.AppliedInterface){$patch['interface-name']=$backup.Policy.'interface-name'}else{$notes+=@('Outbound interface changed outside x2switch; left unchanged.')}
  if($backup.TunChanged){$patch['tun']=@{enable=[bool]$backup.Policy.tun.enable;'auto-route'=[bool]$backup.Policy.tun.'auto-route'}}
  if($patch.Count){[X2Switch.MihomoClient]::Patch($patch)}
  $global=[X2Switch.MihomoClient]::Get('/proxies/GLOBAL');if($global.now -eq $backup.AppliedNode){[X2Switch.MihomoClient]::SelectGlobal($backup.GlobalNode)}else{$notes+=@('GLOBAL selection changed outside x2switch; left unchanged.')}
 }catch{$errors+=@('Mihomo: '+$_.Exception.Message)}
 @{Errors=$errors;Notes=$notes;NeedsRecovery=($errors.Count -gt 0)}
}

try {
 $request=Get-Content -LiteralPath $RequestFile -Raw -Encoding UTF8 | ConvertFrom-Json
 if($Action -eq 'inspect'){
  $result=@{Adapters=(Adapters);Clash=$null;ClashError=$null;Hotspot=$null}
  try{$c=[X2Switch.MihomoClient]::Get('/configs');$p=[X2Switch.MihomoClient]::Get('/proxies');$nodes=@($p.proxies.GetEnumerator() | Where-Object {$_.Value.udp -and $_.Value.type -notin @('Direct','Reject','Selector','URLTest','Fallback','LoadBalance','Relay','Pass','Compatible')} | ForEach-Object {@{Name=$_.Key;Type=$_.Value.type;UDP=[bool]$_.Value.udp}});$result.Clash=@{Mode=$c.mode;Tun=$c.tun;Interface=$c.'interface-name';GlobalNode=$p.proxies.GLOBAL.now;Nodes=$nodes}}catch{$result.ClashError=$_.Exception.Message}
  try{$h=[X2Switch.NativeWifi]::Open();$s=[X2Switch.NativeWifi]::Query($h);$result.Hotspot=@{State=$s.State;SSID=[X2Switch.NativeWifi]::SSID();Peers=$s.Peers;Guid=$s.DeviceId.ToString()}}finally{if($h -ne [IntPtr]::Zero){[X2Switch.NativeWifi]::Close($h)}}
  Save (Join-Path $session 'inspect.json') $result;exit
 }
 $isAdmin=([Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
 if(-not $isAdmin){throw 'Administrator authorization is required.'}
 $sessionRoot=[IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA 'x2switch\sessions'))+[IO.Path]::DirectorySeparatorChar
 if(-not ([IO.Path]::GetFullPath($session)+[IO.Path]::DirectorySeparatorChar).StartsWith($sessionRoot,[StringComparison]::OrdinalIgnoreCase)){throw 'Unexpected session path.'}
 $mutex=[Threading.Mutex]::new($false,'Local\x2switch.Gateway')
 try{$ownsMutex=$mutex.WaitOne(0)}catch [Threading.AbandonedMutexException]{$ownsMutex=$true}
 if(-not $ownsMutex){throw 'Another x2switch worker is running.'}
 if($Action -eq 'repair'){
  $backup=Get-Content -LiteralPath $backupFile -Raw -Encoding UTF8 | ConvertFrom-Json
  $share=New-Object -ComObject HNetCfg.HNetShare;$script:share=$share
  $plan=Get-OwnedSharingPlan $backup (Connections)
  if(-not $plan.Allowed){throw 'Existing sharing is not exclusively owned by this saved x2switch session.'}
  $probe=[X2Switch.NativeWifi]::Open();try{if([X2Switch.NativeWifi]::Query($probe).State -eq 2){throw 'A hotspot is active. Stop it before cleaning orphaned sharing.'}}finally{[X2Switch.NativeWifi]::Close($probe)}
  Save (Join-Path $session ('repair-before-'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'.json')) @{Time=(Get-Date).ToString('o');Sharing=@(Connections | Select-Object Name,Guid,Enabled,Type)}
  Status 'restoring' 'Cleaning only saved x2switch ICS flags. Current proxy policy is preserved.'
  foreach($connection in $plan.Owned){Invoke-IcsChange $connection 'Disable'}
  if(@((Get-OwnedSharingPlan $backup (Connections)).Owned).Count){throw 'Windows did not clear the saved sharing flags.'}
  Status 'stopped' 'Orphaned x2switch ICS flags cleared. Proxy and hotspot settings preserved.' @{NeedsRecovery=$false;Errors=@();Notes=@('ICS-only orphan cleanup.')}
  Event 'Orphaned ICS flags cleared after ownership verification.'
  exit
 }
 if($Action -eq 'recover'){
  $backup=Get-Content -LiteralPath $backupFile -Raw -Encoding UTF8 | ConvertFrom-Json
  Status 'restoring' 'Restoring saved network state.'
  $restored=Restore $backup;Status $(if($restored.NeedsRecovery){'recovery-needed'}else{'stopped'}) 'Recovery finished.' $restored
  exit
 }
 $share=New-Object -ComObject HNetCfg.HNetShare;$script:share=$share
 if(@(Connections | Where-Object Enabled).Count){throw '已有 ICS 共享。若来自异常退出的 x2switch，请先点击“恢复上次会话”清理；其他软件的共享不会被接管。'}
 $adapters=Adapters;$up=$adapters | Where-Object {$_.Guid -eq $request.UpstreamGuid};$ap=$adapters | Where-Object {$_.Guid -eq $request.HotspotGuid}
 if(-not $up -or $up.Status -ne 'Up' -or -not @($up.Gateway | Where-Object {$_}).Count){throw 'Selected upstream is not connected with an IPv4 gateway.'}
 $engine=if($request.Engine -eq 'legacy'){'legacy'}else{'mobile'}
 if(-not $ap -or -not $ap.Wireless -or $ap.Guid -eq $up.Guid){throw 'Select a separate wireless adapter for the hotspot.'}
 if($engine -eq 'legacy' -and (-not $ap.Hosted -or $request.Band -ne 'Auto')){throw 'Legacy Hosted Network supports automatic band selection only.'}
 if($engine -eq 'mobile' -and (-not $ap.Mobile.Supported -or $request.Band -notin $ap.Mobile.Bands)){throw 'The selected adapter does not support this Mobile Hotspot band.'}
 if(@($up.IPv4 | Where-Object {$_ -like '192.168.137.*'}).Count){throw 'The upstream uses the usual ICS subnet. Change the topology before starting.'}
 $c=[X2Switch.MihomoClient]::Get('/configs');$global=[X2Switch.MihomoClient]::Get('/proxies/GLOBAL')
 $node=[X2Switch.MihomoClient]::Get('/proxies/'+[Uri]::EscapeDataString($request.Node));if(-not $node.udp){throw 'Selected proxy does not declare UDP support.'}
 $h=[X2Switch.NativeWifi]::Open();if([X2Switch.NativeWifi]::Query($h).State -eq 2){throw 'A hotspot is already active. x2switch will not take it over.'}
 $backup=@{Version=1;Created=(Get-Date).ToString('o');Engine=$engine;PhysicalHotspotGuid=$ap.Guid;Policy=@{mode=$c.mode;'interface-name'=$c.'interface-name';tun=@{enable=$c.tun.enable;'auto-route'=$c.tun.'auto-route'}};GlobalNode=$global.now;AppliedNode=$request.Node;AppliedInterface=$up.Name;AppliedSsid=$request.Ssid;HotspotProtected=if($engine -eq 'legacy'){[X2Switch.NativeWifi]::Backup($h)}else{$null};HotspotOwned=$false;TunChanged=$false;PublicGuid=$null;PrivateGuid=$null;Interfaces=@();SharingBefore=@(Connections | Select-Object Name,Guid,Enabled,Type);FirewallBefore=@(Get-NetFirewallProfile | Select-Object Name,Enabled);RoutesBefore=@(Get-NetRoute | Select-Object InterfaceIndex,DestinationPrefix,NextHop,RouteMetric)}
 Save $backupFile $backup
 Status 'starting' 'Starting the selected gateway.'
 Event 'Snapshot saved. Applying temporary proxy policy and isolated hotspot.'
 $changed=$true
 [X2Switch.MihomoClient]::SelectGlobal($request.Node)
 $patch=@{mode='global';'interface-name'=$up.Name}
 if(-not $c.tun.enable -or -not $c.tun.'auto-route'){$patch['tun']=@{enable=$true;'auto-route'=$true};$backup.TunChanged=$true;Save $backupFile $backup}
 [X2Switch.MihomoClient]::Patch($patch)
 $verified=[X2Switch.MihomoClient]::Get('/configs');if($verified.mode -ne 'global' -or $verified.'interface-name' -ne $up.Name){throw 'Mihomo did not accept the selected upstream policy.'}
 $public=Get-NetAdapter -IncludeHidden | Where-Object {$_.Name -eq $verified.tun.device} | Select-Object -First 1
 if(-not $public -or $public.Status -ne 'Up'){throw 'The active Mihomo TUN adapter was not found.'}
 $backup.PublicGuid=([guid]$public.InterfaceGuid).ToString();$backup.Interfaces=@((InterfaceSnapshot $public));Save $backupFile $backup
 if($engine -eq 'mobile'){
  $mobile=MobileManager ([guid]$ap.Guid) ([guid]$backup.PublicGuid)
  if($mobile.TetheringOperationalState.ToString() -ne 'Off'){throw 'A mobile hotspot is already active.'}
  $backup.MobileProtected=MobileBackup $mobile;$backup.HotspotOwned=$true;Save $backupFile $backup
  MobileConfigure $mobile $request.Ssid $request.PasswordProtected $request.Band
  MobileStart $mobile;Start-Sleep -Seconds 2
  $connections=Connections;$priv=$connections | Where-Object {$_.Enabled -and $_.Type -eq 1} | Select-Object -First 1
  $backup.OwnedSharingGuids=@($connections | Where-Object Enabled | Select-Object -ExpandProperty Guid);$backup.SharingAfterMobile=@($connections | Select-Object Name,Guid,Enabled,Type);$backup.AdaptersAfterMobile=@(Get-NetAdapter -IncludeHidden | Where-Object {$_.Status -eq 'Up'} | Select-Object Name,InterfaceDescription,InterfaceGuid,ifIndex);Save $backupFile $backup
  if(-not $priv -or -not @($connections | Where-Object {$_.Enabled -and $_.Type -eq 0 -and $_.Guid -eq $backup.PublicGuid}).Count){
   # Some Windows builds create the radio/AP without publishing full ICS flags.
   # Identify the actual virtual AP by its PnP parent before configuring ICS.
   $candidates=@();foreach($port in (Get-NetAdapter -IncludeHidden | Where-Object {$_.Status -eq 'Up' -and [guid]$_.InterfaceGuid -ne [guid]$ap.Guid -and [guid]$_.InterfaceGuid -ne [guid]$up.Guid -and [guid]$_.InterfaceGuid -ne [guid]$backup.PublicGuid})){
    $dev=Get-CimInstance Win32_NetworkAdapter | Where-Object {$_.GUID -and [guid]$_.GUID -eq [guid]$port.InterfaceGuid}
    if($dev -and (IsDescendant $dev.PNPDeviceID $ap.Pnp)){$candidates+=@($port)}
   }
   if($candidates.Count -ne 1){$cache=Join-Path $env:LOCALAPPDATA 'x2switch\compatibility.json';$known=@{};if(Test-Path -LiteralPath $cache){$known=[X2Switch.Json]::Read([IO.File]::ReadAllText($cache))};$known[$ap.Guid+'|'+$ap.DriverVersion+'|'+[Environment]::OSVersion.Version.Build]=@{MobileBindingFailure=$true};Save $cache $known;throw 'Windows did not expose one unambiguous virtual hotspot on the selected USB adapter.'}
   $private=$candidates[0];$privateId=[guid]$private.InterfaceGuid;$backup.PrivateGuid=$privateId.ToString();$backup.Interfaces+=@((InterfaceSnapshot $private));Save $backupFile $backup
   foreach($existing in ($connections | Where-Object Enabled)){$existing.Config.DisableSharing()}
   $connections=Connections;$pub=$connections | Where-Object {$_.Guid -eq $backup.PublicGuid};$priv=$connections | Where-Object {$_.Guid -eq $backup.PrivateGuid}
   if(-not $pub -or -not $priv){throw 'The native hotspot adapter is unavailable to ICS.'}
   Invoke-IcsChange $pub 'Public';Invoke-IcsChange $priv 'Private'
   if($mobile.TetheringOperationalState.ToString() -ne 'On'){MobileStart $mobile}
   $connections=Connections;$backup.OwnedSharingGuids=@($connections | Where-Object Enabled | Select-Object -ExpandProperty Guid);Save $backupFile $backup
   if(-not @($connections | Where-Object {$_.Enabled -and $_.Type -eq 0 -and $_.Guid -eq $backup.PublicGuid}).Count -or -not @($connections | Where-Object {$_.Enabled -and $_.Type -eq 1 -and $_.Guid -eq $backup.PrivateGuid}).Count){throw 'Windows did not retain the TUN-to-hotspot ICS relationship.'}
  }else{$privateId=[guid]$priv.Guid;$private=Get-NetAdapter -IncludeHidden | Where-Object {[guid]$_.InterfaceGuid -eq $privateId}}
 }else{
  $backup.HotspotOwned=$true;Save $backupFile $backup
  [X2Switch.NativeWifi]::Configure($h,$request.Ssid,$request.PasswordProtected)
  [X2Switch.NativeWifi]::Start($h);Start-Sleep -Seconds 2
  $privateId=[X2Switch.NativeWifi]::Query($h).DeviceId;$private=Get-NetAdapter -IncludeHidden | Where-Object {[guid]$_.InterfaceGuid -eq $privateId}
  $backup.Interfaces+=@((InterfaceSnapshot $private));$backup.PrivateGuid=$privateId.ToString();Save $backupFile $backup
  $connections=Connections;$pub=$connections | Where-Object {$_.Guid -eq $backup.PublicGuid};$priv=$connections | Where-Object {$_.Guid -eq $backup.PrivateGuid}
  if(-not $pub -or -not $priv){throw 'Windows did not expose the TUN/AP pair to ICS.'}
  Event 'Enabling public TUN sharing.'
  Invoke-IcsChange $pub 'Public'
  # Enabling ICS may stop/recreate Hosted Network. Reopen the private side afterwards.
  if([X2Switch.NativeWifi]::Query($h).State -ne 2){[X2Switch.NativeWifi]::Start($h);Start-Sleep -Seconds 2}
  if([X2Switch.NativeWifi]::Query($h).DeviceId -ne $privateId){throw 'The hotspot interface changed while enabling public sharing.'}
  $priv=Connections | Where-Object {$_.Guid -eq $backup.PrivateGuid}
  Event 'Enabling private hotspot sharing.'
  Invoke-IcsChange $priv 'Private'
  if([X2Switch.NativeWifi]::Query($h).State -ne 2){[X2Switch.NativeWifi]::Start($h)}
 }
 $backup.PrivateGuid=$privateId.ToString();Save $backupFile $backup
 $device=Get-CimInstance Win32_NetworkAdapter | Where-Object {$_.GUID -and [guid]$_.GUID -eq $privateId}
 if(-not (IsDescendant $device.PNPDeviceID $ap.Pnp)){throw 'Windows started the hotspot on a different physical adapter; aborting.'}
 Status 'starting' 'Verifying ICS, Mihomo policy and IPv4 forwarding.'
 $health=$null
 for($attempt=0;$attempt -lt 5;$attempt++){
  $health=Get-GatewayHealth $backup.PublicGuid $backup.PrivateGuid $up.Guid $up.Name $request.Node
  if($health.Healthy){break};Start-Sleep -Seconds 2
 }
 if(-not $health.Healthy){throw ('Gateway validation failed: '+($health.Reasons -join ' '))}
 $started=Get-Date;$deadline=if([int]$request.DurationSeconds -gt 0){$started.AddSeconds([int]$request.DurationSeconds)}else{[DateTime]::MaxValue};$failures=0;$lastPoll=[DateTime]::MinValue
 $metrics=@{};$healthFailures=0
 while((Get-Date) -lt $deadline -and -not (Test-Path -LiteralPath (Join-Path $session 'stop.signal'))){
  $heartbeat=Join-Path $session 'heartbeat';if(-not (Test-Path -LiteralPath $heartbeat) -or ((Get-Date).ToUniversalTime()-(Get-Item -LiteralPath $heartbeat).LastWriteTimeUtc).TotalSeconds -gt 35){throw 'The client heartbeat stopped; restoring the gateway.'}
  if($engine -eq 'mobile'){if($mobile.TetheringOperationalState.ToString() -ne 'On'){throw 'Windows Mobile Hotspot stopped unexpectedly.'};$peers=$mobile.ClientCount}else{$apStatus=[X2Switch.NativeWifi]::Query($h);if($apStatus.State -ne 2){throw 'The native hotspot stopped unexpectedly.'};$peers=$apStatus.Peers}
  $extra=@{peers=$peers;engine=$engine;band=$request.Band;actualBand=if($engine -eq 'legacy'){[X2Switch.NativeWifi]::ActualBand($h)}else{$null};started=$started.ToString('o');expires=if($deadline -eq [DateTime]::MaxValue){$null}else{$deadline.ToString('o')};gateway=@((Get-NetIPAddress -InterfaceIndex $private.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue).IPAddress);upstream=$up.Name;hotspot=$ap.Name;ssid=$request.Ssid;node=$request.Node}
  if(((Get-Date)-$lastPoll).TotalSeconds -ge 10){
   try{$health=Get-GatewayHealth $backup.PublicGuid $backup.PrivateGuid $up.Guid $up.Name $request.Node;$live=[X2Switch.MihomoClient]::Get('/connections');$cs=@($live.connections | Where-Object {$_.metadata.type -eq 'Tun'});$metrics=@{tcp=@($cs | Where-Object {$_.metadata.network -eq 'tcp'}).Count;udp=@($cs | Where-Object {$_.metadata.network -eq 'udp'}).Count;direct=@($cs | Where-Object {$_.chains -contains 'DIRECT'}).Count;totalUpload=$live.uploadTotal;totalDownload=$live.downloadTotal};$failures=0}catch{$failures++;$health=@{Healthy=$false;Reasons=@('Unable to verify Mihomo and gateway: '+$_.Exception.Message)};$metrics=@{}}
   $lastPoll=Get-Date
   if($health.Healthy){$healthFailures=0}else{$healthFailures++;if($healthFailures -ge 2){throw ('Gateway path failed verification: '+($health.Reasons -join ' '))}}
   foreach($key in $metrics.Keys){$extra[$key]=$metrics[$key]}
   $extra.gatewayHealthy=[bool]$health.Healthy;$extra.internetVerified=$false
   [IO.File]::AppendAllText((Join-Path $session 'metrics.jsonl'),([X2Switch.Json]::Write(($extra+@{time=(Get-Date).ToString('o')}))+"`n"),[Text.UTF8Encoding]::new($false))
  }
  foreach($key in $metrics.Keys){$extra[$key]=$metrics[$key]}
  $extra.gatewayHealthy=[bool]$health.Healthy;$extra.internetVerified=$false
  if($health.Healthy){Status 'running' 'Local gateway verified. Internet and game access require client testing.' $extra}else{Status 'degraded' ($health.Reasons -join ' ') $extra}
  Start-Sleep -Seconds 3
 }
} catch {
 $failure=$_.Exception.Message
 try{Event ($failure+' '+$_.ScriptStackTrace);Status $(if($changed -and $backup){'failing'}else{'error'}) $failure}catch{}
} finally {
 if($changed -and $backup){
  Status 'restoring' 'Restoring the original network and proxy state.'
  $restored=Restore $backup
  $phase=if($restored.NeedsRecovery){'recovery-needed'}elseif($failure){'error'}else{'stopped'}
  Status $phase $(if($failure){$failure}else{'Stopped; original settings restored.'}) $restored
  Event $(if($restored.NeedsRecovery){'Restoration needs attention.'}else{'Original settings restored.'})
 }
 if($h -and $h -ne [IntPtr]::Zero){[X2Switch.NativeWifi]::Close($h)}
 if($mutex){try{$mutex.ReleaseMutex()}catch{};$mutex.Dispose()}
}
