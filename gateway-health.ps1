# Read-only evidence checks, shared by startup, periodic monitoring and regression tests.
function Test-GatewayEvidence($Evidence) {
 $reasons=@()
 if(-not $Evidence.PublicShared){$reasons+='Mihomo TUN is no longer the public ICS interface.'}
 if(-not $Evidence.PrivateShared){$reasons+='The hotspot is no longer the private ICS interface.'}
 if(-not $Evidence.PublicUp){$reasons+='The original Mihomo TUN adapter is unavailable.'}
 if(-not $Evidence.PrivateUp){$reasons+='The hotspot adapter is unavailable.'}
 if(-not $Evidence.UpstreamUp){$reasons+='The selected upstream is disconnected.'}
 if(-not $Evidence.PublicForwarding -or -not $Evidence.PrivateForwarding){$reasons+='IPv4 forwarding is unavailable on the TUN or hotspot.'}
 if(-not $Evidence.Gateway){$reasons+='The hotspot has no usable IPv4 gateway.'}
 if(-not $Evidence.PolicyMatches){$reasons+='Mihomo mode, node, outbound interface or TUN changed outside this session.'}
 @{Healthy=($reasons.Count -eq 0);Reasons=$reasons;Gateway=@($Evidence.Gateway)}
}
function Get-GatewayHealth($PublicGuid,$PrivateGuid,$UpstreamGuid,$UpstreamName,$Node) {
 $connections=Connections
 $ports=@(Get-NetAdapter -IncludeHidden)
 $public=$ports | Where-Object {[guid]$_.InterfaceGuid -eq [guid]$PublicGuid} | Select-Object -First 1
 $private=$ports | Where-Object {[guid]$_.InterfaceGuid -eq [guid]$PrivateGuid} | Select-Object -First 1
 $upstream=$ports | Where-Object {[guid]$_.InterfaceGuid -eq [guid]$UpstreamGuid} | Select-Object -First 1
 $ip=@(Get-NetIPInterface -AddressFamily IPv4)
 $config=[X2Switch.MihomoClient]::Get('/configs')
 $global=[X2Switch.MihomoClient]::Get('/proxies/GLOBAL')
 $gateway=@();if($private){$gateway=@(Get-NetIPAddress -InterfaceIndex $private.ifIndex -AddressFamily IPv4 | Where-Object {$_.IPAddress -notlike '169.254.*' -and $_.IPAddress -ne '0.0.0.0'} | Select-Object -ExpandProperty IPAddress)}
 Test-GatewayEvidence @{
  PublicShared=(@($connections | Where-Object {$_.Enabled -and $_.Type -eq 0 -and [guid]$_.Guid -eq [guid]$PublicGuid}).Count -eq 1)
  PrivateShared=(@($connections | Where-Object {$_.Enabled -and $_.Type -eq 1 -and [guid]$_.Guid -eq [guid]$PrivateGuid}).Count -eq 1)
  PublicUp=($public -and $public.Status -eq 'Up');PrivateUp=($private -and $private.Status -eq 'Up');UpstreamUp=($upstream -and $upstream.Status -eq 'Up')
  PublicForwarding=($public -and @($ip | Where-Object {$_.InterfaceIndex -eq $public.ifIndex -and $_.Forwarding.ToString() -eq 'Enabled'}).Count -gt 0)
  PrivateForwarding=($private -and @($ip | Where-Object {$_.InterfaceIndex -eq $private.ifIndex -and $_.Forwarding.ToString() -eq 'Enabled'}).Count -gt 0)
  Gateway=$gateway
  PolicyMatches=($config.mode -eq 'global' -and $config.'interface-name' -eq $UpstreamName -and $global.now -eq $Node -and $config.tun.enable -and $config.tun.'auto-route' -and $public -and $config.tun.device -eq $public.Name)
 }
}
