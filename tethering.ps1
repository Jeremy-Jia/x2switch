Add-Type -AssemblyName System.Runtime.WindowsRuntime
[Windows.Devices.WiFi.WiFiAdapter,Windows.Devices.WiFi,ContentType=WindowsRuntime] | Out-Null
[Windows.Networking.Connectivity.NetworkInformation,Windows.Networking.Connectivity,ContentType=WindowsRuntime] | Out-Null
[Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager,Windows.Networking.NetworkOperators,ContentType=WindowsRuntime] | Out-Null
[Windows.Networking.NetworkOperators.NetworkOperatorTetheringAccessPointConfiguration,Windows.Networking.NetworkOperators,ContentType=WindowsRuntime] | Out-Null
function AwaitOperation($operation,[Type]$type){
 $method=([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {$_.Name -eq 'AsTask' -and $_.IsGenericMethod -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'})[0]
 $task=$method.MakeGenericMethod($type).Invoke($null,@($operation));if(-not $task.Wait(15000)){throw 'The Windows hotspot API timed out.'};$task.Result
}
function AwaitAction($operation){
 $method=([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {$_.Name -eq 'AsTask' -and -not $_.IsGenericMethod -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction'})[0]
 $task=$method.Invoke($null,@($operation));if(-not $task.Wait(15000)){throw 'The Windows hotspot configuration API timed out.'}
}
function WifiAdapters { @(AwaitOperation ([Windows.Devices.WiFi.WiFiAdapter]::FindAllAdaptersAsync()) ([System.Collections.Generic.IReadOnlyList[Windows.Devices.WiFi.WiFiAdapter]])) }
function MobileManager([guid]$privateId,[guid]$publicId){
 $adapter=WifiAdapters | Where-Object {$_.NetworkAdapter.NetworkAdapterId -eq $privateId} | Select-Object -First 1
 if(-not $adapter){throw 'Windows did not expose the selected Wi-Fi adapter to Mobile Hotspot.'}
 $profile=[Windows.Networking.Connectivity.NetworkInformation]::GetConnectionProfiles() | Where-Object {$_.NetworkAdapter.NetworkAdapterId -eq $publicId} | Select-Object -First 1
 if(-not $profile){throw 'Windows did not expose the selected TUN connection profile.'}
 [Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager]::CreateFromConnectionProfile($profile,$adapter.NetworkAdapter)
}
function MobileCapabilities([guid]$privateId){
 $profile=[Windows.Networking.Connectivity.NetworkInformation]::GetConnectionProfiles() | Where-Object {$_.GetNetworkConnectivityLevel().ToString() -eq 'InternetAccess'} | Select-Object -First 1
 if(-not $profile){throw 'No active connection profile for the capability check.'}
 $m=MobileManager $privateId $profile.NetworkAdapter.NetworkAdapterId;$c=$m.GetCurrentAccessPointConfiguration()
 $bands=@();foreach($name in [Enum]::GetNames($c.Band.GetType())){if($c.IsBandSupported([Enum]::Parse($c.Band.GetType(),$name))){$bands+=@($name)}}
 @{Supported=$true;Bands=$bands;State=$m.TetheringOperationalState.ToString()}
}
function MobileBackup($manager){$c=$manager.GetCurrentAccessPointConfiguration();[X2Switch.Secrets]::Protect([X2Switch.Json]::Write(@{Ssid=$c.Ssid;Passphrase=$c.Passphrase;Band=$c.Band.ToString();Authentication=$c.AuthenticationKind.ToString()}))}
function MobileConfigure($manager,$ssid,$passwordProtected,$band){
 $c=$manager.GetCurrentAccessPointConfiguration();$c.Ssid=$ssid
 if($passwordProtected){$c.Passphrase=[X2Switch.Secrets]::Unprotect($passwordProtected)}
 $value=[Enum]::Parse($c.Band.GetType(),$band);if(-not $c.IsBandSupported($value)){throw 'The selected Wi-Fi adapter does not support the requested hotspot band.'};$c.Band=$value
 $auth=[Enum]::Parse($c.AuthenticationKind.GetType(),'Wpa2');if(-not $c.IsAuthenticationKindSupported($auth)){throw 'WPA2 is not available on the selected adapter.'};$c.AuthenticationKind=$auth
 AwaitAction ($manager.ConfigureAccessPointAsync($c))
}
function MobileStart($manager){$r=AwaitOperation ($manager.StartTetheringAsync()) ([Windows.Networking.NetworkOperators.NetworkOperatorTetheringOperationResult]);if($r.Status.ToString() -ne 'Success'){throw ('Windows hotspot start failed: '+$r.Status+' '+$r.AdditionalErrorMessage)}}
function MobileStop($manager){if($manager.TetheringOperationalState.ToString() -ne 'Off'){$r=AwaitOperation ($manager.StopTetheringAsync()) ([Windows.Networking.NetworkOperators.NetworkOperatorTetheringOperationResult]);if($r.Status.ToString() -ne 'Success'){throw ('Windows hotspot stop failed: '+$r.Status)}}}
function MobileRestore($manager,$protected){$saved=[X2Switch.Json]::Read([X2Switch.Secrets]::Unprotect($protected));$c=$manager.GetCurrentAccessPointConfiguration();$c.Ssid=$saved.Ssid;$c.Passphrase=$saved.Passphrase;$c.Band=[Enum]::Parse($c.Band.GetType(),$saved.Band);$c.AuthenticationKind=[Enum]::Parse($c.AuthenticationKind.GetType(),$saved.Authentication);AwaitAction ($manager.ConfigureAccessPointAsync($c))}
function IsDescendant($child,$parent){for($i=0;$i -lt 8 -and $child;$i++){if($child -eq $parent){return $true};$child=(Get-PnpDeviceProperty -InstanceId $child -KeyName DEVPKEY_Device_Parent -ErrorAction SilentlyContinue).Data};$false}
