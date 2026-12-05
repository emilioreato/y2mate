$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'Hace falta .NET Framework 4.8 o 4.8.1 en Windows x64.'
}

$source = Join-Path $PSScriptRoot 'src'
$extras = Split-Path -Parent $PSScriptRoot
$root = Split-Path -Parent $extras
$output = Join-Path $root 'Abrir Descarga Local.exe'
$icon = Join-Path $source 'DescargaLocal.ico'
$references = @(
    'WPF\PresentationFramework.dll', 'WPF\PresentationCore.dll', 'WPF\WindowsBase.dll',
    'System.Xaml.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll',
    'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll'
)
$arguments = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/warnaserror+',
    '/codepage:65001', "/out:$output", "/win32manifest:$source\app.manifest",
    "/resource:$source\Main.xaml,Main.xaml"
)
if (Test-Path -LiteralPath $icon) {
    $arguments += "/win32icon:$icon"
    $arguments += "/resource:$icon,DescargaLocal.ico"
}
$arguments += $references | ForEach-Object { "/reference:$(Join-Path $framework $_)" }
$arguments += Get-ChildItem -LiteralPath $source -Filter '*.cs' | ForEach-Object FullName
& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw 'La compilación falló.' }

$portable = Join-Path $extras 'Para compartir - Descarga Local.zip'
Compress-Archive -LiteralPath $output -DestinationPath $portable -Force
Get-Item -LiteralPath $output, $portable | Select-Object Name, Length
