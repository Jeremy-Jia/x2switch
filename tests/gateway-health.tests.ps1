$ErrorActionPreference='Stop'
. (Join-Path (Split-Path $PSScriptRoot -Parent) 'gateway-health.ps1')
$good=@{PublicShared=$true;PrivateShared=$true;PublicUp=$true;PrivateUp=$true;UpstreamUp=$true;PublicForwarding=$true;PrivateForwarding=$true;Gateway=@('192.168.137.1');PolicyMatches=$true}
if(-not (Test-GatewayEvidence $good).Healthy){throw 'Valid gateway rejected.'}
foreach($key in @('PublicShared','PrivateShared','PublicUp','PrivateUp','UpstreamUp','PublicForwarding','PrivateForwarding','PolicyMatches')){
 $bad=$good.Clone();$bad[$key]=$false;$result=Test-GatewayEvidence $bad
 if($result.Healthy -or -not $result.Reasons.Count){throw ('Broken gateway accepted: '+$key)}
}
$bad=$good.Clone();$bad.Gateway=@();if((Test-GatewayEvidence $bad).Healthy){throw 'Missing gateway accepted.'}
Write-Output 'PASS: ICS loss, replaced TUN, disconnected upstream/AP, forwarding loss, missing gateway and policy changes.'
