# Compile GlassDock.exe avec le compilateur C# fourni par Windows (.NET Framework 4.8) — aucune installation requise.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$fw  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = "$fw\WPF"
$csc = "$fw\csc.exe"

$common = @('/nologo', '/target:winexe', '/optimize+', '/platform:anycpu', '/codepage:65001', '/nowarn:618',
  '/resource:src\Styles.xaml,Styles.xaml',
  '/win32manifest:src\app.manifest',
  "/r:$wpf\PresentationFramework.dll", "/r:$wpf\PresentationCore.dll", "/r:$wpf\WindowsBase.dll",
  '/r:System.Xaml.dll', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll',
  '/r:System.Runtime.Serialization.dll', '/r:Microsoft.CSharp.dll', '/r:System.Core.dll')
$sources = Get-ChildItem src\*.cs | ForEach-Object { $_.FullName }

# 1) compilation sans icône, pour générer l'icône
& $csc @common '/out:GlassDock.exe' $sources
if ($LASTEXITCODE -ne 0) { throw "Échec de la compilation" }
New-Item -ItemType Directory -Force assets | Out-Null
& .\GlassDock.exe --make-icon assets\app.ico | Out-Null
Start-Sleep -Milliseconds 300

# 2) compilation finale avec l'icône
& $csc @common '/win32icon:assets\app.ico' '/out:GlassDock.exe' $sources
if ($LASTEXITCODE -ne 0) { throw "Échec de la compilation" }
Write-Host "OK -> $PSScriptRoot\GlassDock.exe"
