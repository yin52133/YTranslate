param([switch]$Run)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$metadata = Join-Path $env:windir 'System32\WinMetadata'
$csc = Join-Path $framework 'csc.exe'
if (-not (Test-Path $csc)) { throw 'The Windows .NET Framework compiler is unavailable.' }

$refs = @('System.Drawing', 'System.Windows.Forms', 'System.Net.Http', 'System.Runtime.Serialization', 'System.Web.Extensions', 'System.Security' | ForEach-Object { "/r:$_.dll" })
$refs += 'System.Runtime', 'System.Runtime.WindowsRuntime' | ForEach-Object { "/r:$framework\$_.dll" }
$refs += 'Foundation', 'Graphics', 'Media', 'Globalization', 'Storage' | ForEach-Object { "/r:$metadata\Windows.$_.winmd" }
$exe = Join-Path $PSScriptRoot 'YTranslate.exe'
$sources = 'Program.cs', 'SettingsDialog.cs', 'WindowsSettings.cs', 'Translation.cs', 'Capture.cs' | ForEach-Object { Join-Path $PSScriptRoot $_ }
& $csc /nologo /warnaserror+ /unsafe+ /target:winexe /platform:x64 /optimize+ /codepage:65001 "/out:$exe" $refs $sources
if ($LASTEXITCODE -ne 0) { throw "YTranslate build failed ($LASTEXITCODE)." }
if ($Run) { Start-Process -FilePath $exe }
