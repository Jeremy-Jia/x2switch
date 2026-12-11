$ErrorActionPreference='Stop'
. (Join-Path (Split-Path $PSScriptRoot -Parent) 'session-recovery.ps1')
$id='11111111-1111-1111-1111-111111111111';$other='22222222-2222-2222-2222-222222222222'
$backup=@{PublicGuid=$id;PrivateGuid=$null}
$plan=Get-OwnedSharingPlan $backup @(@{Guid=$id;Enabled=$true;Type=0})
if(-not $plan.Allowed -or $plan.Owned.Count -ne 1){throw 'Owned orphan rejected.'}
if((Get-OwnedSharingPlan $backup @(@{Guid=$id;Enabled=$true},@{Guid=$other;Enabled=$true})).Allowed){throw 'Foreign sharing allowed for cleanup.'}
if((Get-OwnedSharingPlan @{} @()).Allowed){throw 'Missing ownership allowed.'}
Add-Type @'
using System.Runtime.InteropServices;
public class FakeIcs {
 public int Calls;public bool Enabled;public bool ApplyBeforeThrow;public int Type;
 public void EnableSharing(int role){Calls++;if(ApplyBeforeThrow||Calls>=3){Enabled=true;Type=role;}if(Calls<3)throw new COMException("Transient event notification",unchecked((int)0x80040201));}
 public void DisableSharing(){Enabled=false;}
}
'@
function Connections {@{Guid=$id;Enabled=$script:fake.Enabled;Type=$script:fake.Type;Config=$script:fake}}
$script:fake=New-Object FakeIcs
Invoke-IcsChange @{Guid=$id;Config=$script:fake} 'Public'
if($script:fake.Calls -ne 3 -or -not $script:fake.Enabled){throw 'Transient COM failure was not retried.'}
$script:fake=New-Object FakeIcs;$script:fake.ApplyBeforeThrow=$true
Invoke-IcsChange @{Guid=$id;Config=$script:fake} 'Private'
if($script:fake.Calls -ne 1 -or $script:fake.Type -ne 1){throw 'Applied sharing was retried despite matching state.'}
Invoke-IcsChange @{Guid=$id;Config=$script:fake} 'Disable'
if($script:fake.Enabled){throw 'Owned sharing did not clear.'}
Write-Output 'PASS: orphan ownership, foreign-sharing refusal, transient COM retry and applied-state reconciliation.'
