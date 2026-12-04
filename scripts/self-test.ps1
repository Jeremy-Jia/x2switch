param([string]$BundleDirectory)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
if(-not $BundleDirectory){$BundleDirectory=Join-Path $repo 'artifacts\app'}
$exe=Join-Path $BundleDirectory 'x2switch.exe'
$version=([IO.File]::ReadAllText((Join-Path $repo 'version.txt'))).Trim()
$info=[Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
if($info.ProductName -ne 'x2switch' -or $info.FileVersion -ne ($version+'.0')){throw 'Executable product/version metadata mismatch.'}
foreach($name in @('gateway.ps1','tethering.ps1')){
 $tokens=$null;$errors=$null;[void][Management.Automation.Language.Parser]::ParseFile((Join-Path $BundleDirectory $name),[ref]$tokens,[ref]$errors)
 if($errors.Count){throw ($errors | Out-String)}
}
Add-Type -AssemblyName PresentationFramework
$stream=[IO.File]::OpenRead((Join-Path $BundleDirectory 'Theme.xaml'))
try{$theme=[Windows.Markup.XamlReader]::Load($stream);if($theme.Count -lt 10){throw 'Theme resource dictionary incomplete.'}}finally{$stream.Dispose()}
$assembly=[Reflection.Assembly]::LoadFrom($exe)
$stream=$assembly.GetManifestResourceStream('x2switch.icon.png')
if(-not $stream){throw 'Embedded window icon missing.'}
try{$decoder=[Windows.Media.Imaging.BitmapDecoder]::Create($stream,[Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,[Windows.Media.Imaging.BitmapCacheOption]::OnLoad);if($decoder.Frames[0].PixelWidth -ne 256){throw 'Embedded window icon dimension mismatch.'}}finally{$stream.Dispose()}
$iconPath=Join-Path $repo 'assets\app.ico'
$reader=New-Object IO.BinaryReader([IO.File]::OpenRead($iconPath))
try{if($reader.ReadUInt16() -ne 0 -or $reader.ReadUInt16() -ne 1 -or $reader.ReadUInt16() -ne 7){throw 'Multi-resolution Windows icon header invalid.'}}finally{$reader.Dispose()}
Add-Type -AssemblyName System.Drawing
$icon=[Drawing.Icon]::ExtractAssociatedIcon($exe)
try{if(-not $icon -or $icon.Width -lt 16){throw 'Win32 executable icon missing.'}}finally{if($icon){$icon.Dispose()}}
Write-Output ('PASS: '+$version+' metadata, PowerShell syntax, WPF theme, embedded PNG, and Win32 icon.')
