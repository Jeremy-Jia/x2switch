param([string]$Destination)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
if(-not $Destination){$Destination=Join-Path $repo 'artifacts\app'}
$Destination=[IO.Path]::GetFullPath($Destination)
$framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler=Join-Path $framework 'csc.exe'
if(-not (Test-Path -LiteralPath $compiler)){throw 'Windows x64 and .NET Framework 4.8 are required.'}
foreach($name in @('app.ico','app.png')){if(-not (Test-Path -LiteralPath (Join-Path $repo ('assets\'+$name)))){throw 'Icon assets missing. Run scripts/generate-icon.ps1 first.'}}
New-Item -ItemType Directory -Path $Destination -Force | Out-Null
$references=@('System.dll','System.Core.dll','System.Web.Extensions.dll','System.Security.dll','System.Xaml.dll') | ForEach-Object {'/reference:'+(Join-Path $framework $_)}
$references+=@('PresentationFramework.dll','PresentationCore.dll','WindowsBase.dll') | ForEach-Object {'/reference:'+(Join-Path (Join-Path $framework 'WPF') $_)}
$sources=@('AssemblyInfo.cs','Core.cs','App.cs') | ForEach-Object {Join-Path $repo $_}
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /utf8output ('/win32manifest:'+(Join-Path $repo 'app.manifest')) ('/win32icon:'+(Join-Path $repo 'assets\app.ico')) ('/resource:'+(Join-Path $repo 'assets\app.png')+',x2switch.icon.png') ('/out:'+(Join-Path $Destination 'x2switch.exe')) $references $sources
if($LASTEXITCODE -ne 0){throw 'C# compilation failed.'}
foreach($name in @('gateway.ps1','tethering.ps1','gateway-health.ps1','session-recovery.ps1')){[IO.File]::WriteAllText((Join-Path $Destination $name),[IO.File]::ReadAllText((Join-Path $repo $name),[Text.Encoding]::UTF8),[Text.UTF8Encoding]::new($true))}
foreach($name in @('Theme.xaml','README.md','CHANGELOG.md')){Copy-Item -LiteralPath (Join-Path $repo $name) -Destination (Join-Path $Destination $name)}
foreach($folder in @('docs','assets')){New-Item -ItemType Directory -Path (Join-Path $Destination $folder) -Force | Out-Null}
Copy-Item -LiteralPath (Join-Path $repo 'docs\Compatibility.md') -Destination (Join-Path $Destination 'docs\Compatibility.md')
Copy-Item -LiteralPath (Join-Path $repo 'assets\app.png') -Destination (Join-Path $Destination 'assets\app.png')
$appPath=Join-Path $Destination 'x2switch.exe'
Write-Output ('Built: '+$appPath)
