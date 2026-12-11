function Get-OwnedSharingPlan($Backup,$Sharing) {
 $owned=@($Backup.PublicGuid,$Backup.PrivateGuid)+@($Backup.OwnedSharingGuids)
 $owned=@($owned | Where-Object {$_} | ForEach-Object {([guid]$_).ToString()})
 $active=@($Sharing | Where-Object Enabled)
 $foreign=@($active | Where-Object {([guid]$_.Guid).ToString() -notin $owned})
 @{Allowed=($owned.Count -gt 0 -and $foreign.Count -eq 0);Owned=@($active | Where-Object {([guid]$_.Guid).ToString() -in $owned});Foreign=$foreign}
}
function Invoke-IcsChange($Connection,[ValidateSet('Public','Private','Disable')]$Role) {
 for($attempt=0;$attempt -lt 3;$attempt++){
  try{
   $current=Connections | Where-Object {$_.Guid -eq $Connection.Guid} | Select-Object -First 1
   if(-not $current){throw ('ICS interface disappeared: '+$Role)}
   if($Role -eq 'Disable'){$current.Config.DisableSharing()}else{$current.Config.EnableSharing($(if($Role -eq 'Public'){0}else{1}))};return
  }
  catch{
   # ICS occasionally applies the flag even when COM event notification fails.
   $fresh=Connections | Where-Object {$_.Guid -eq $Connection.Guid} | Select-Object -First 1
   if($fresh -and (($Role -eq 'Disable' -and -not $fresh.Enabled) -or ($Role -eq 'Public' -and $fresh.Enabled -and $fresh.Type -eq 0) -or ($Role -eq 'Private' -and $fresh.Enabled -and $fresh.Type -eq 1))){return}
   $cause=$_.Exception;while($cause.InnerException){$cause=$cause.InnerException}
   if($attempt -eq 2 -or $cause.HResult -ne -2147220991){throw ('ICS '+$Role+' failed: '+$_.Exception.Message)}
   Start-Sleep -Milliseconds 750
  }
 }
}
