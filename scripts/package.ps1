param([string]$OutputDirectory,[switch]$SkipBuild)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$version=([IO.File]::ReadAllText((Join-Path $repo 'version.txt'))).Trim()
if($version -notmatch '^\d+\.\d+\.\d+$'){throw 'Invalid version.txt value.'}
if(-not $OutputDirectory){$OutputDirectory=Join-Path $repo 'artifacts\release'}
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
$bundle=Join-Path $repo 'artifacts\app'
if(-not $SkipBuild){& (Join-Path $PSScriptRoot 'build.ps1') -Destination $bundle}
foreach($required in @('x2switch.exe','gateway.ps1','tethering.ps1','gateway-health.ps1','session-recovery.ps1','Theme.xaml','README.md','docs\Compatibility.md','assets\app.png')){if(-not (Test-Path -LiteralPath (Join-Path $bundle $required))){throw ('Missing runtime file: '+$required)}}
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$binary=Join-Path $OutputDirectory ('x2switch-'+$version+'-windows-x64.zip')
Compress-Archive -LiteralPath @('x2switch.exe','gateway.ps1','tethering.ps1','gateway-health.ps1','session-recovery.ps1','Theme.xaml','README.md','CHANGELOG.md','docs','assets' | ForEach-Object {Join-Path $bundle $_}) -DestinationPath $binary -Force
$sourceNames=@('App.cs','Core.cs','AssemblyInfo.cs','Theme.xaml','gateway.ps1','tethering.ps1','gateway-health.ps1','session-recovery.ps1','app.manifest','version.txt','README.md','CHANGELOG.md','.gitignore','.gitattributes','assets','scripts','tests','docs','release-notes','.github')
$source=Join-Path $OutputDirectory ('x2switch-'+$version+'-source.zip')
Compress-Archive -LiteralPath @($sourceNames | ForEach-Object {Join-Path $repo $_}) -DestinationPath $source -Force
$hashFile=Join-Path $OutputDirectory 'SHA256SUMS.txt'
@($binary,$source) | ForEach-Object {$hash=Get-FileHash -LiteralPath $_ -Algorithm SHA256;($hash.Hash.ToLowerInvariant()+'  '+[IO.Path]::GetFileName($hash.Path))} | Set-Content -LiteralPath $hashFile -Encoding ascii
Write-Output ('Release package: '+$binary)
Write-Output ('Source package: '+$source)
