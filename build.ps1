$ErrorActionPreference = 'Stop'

$frameworkFolder = if ([Environment]::Is64BitOperatingSystem) { 'Framework64' } else { 'Framework' }
$framework = Join-Path $env:WINDIR "Microsoft.NET\$frameworkFolder\v4.0.30319"
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw '.NET Framework 4.8 or later is required to build SideNotes.'
}

$source = Join-Path $PSScriptRoot 'src'
$output = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Path $output -Force | Out-Null
$exe = Join-Path $output 'SideNotes.exe'
$arguments = @('/nologo', '/noconfig', '/target:winexe', '/platform:anycpu', '/optimize+', '/warnaserror+', '/codepage:65001')
$arguments += "/out:$exe"
$arguments += "/win32manifest:$(Join-Path $source 'app.manifest')"
$arguments += "/win32icon:$(Join-Path $source 'SideNotes.ico')"

$assemblies = @(
    'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Runtime.Serialization.dll',
    'System.Windows.Forms.dll', 'System.Xaml.dll', 'System.Xml.dll', 'WPF\WindowsBase.dll',
    'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll', 'WPF\UIAutomationTypes.dll'
)
foreach ($assembly in $assemblies) {
    $arguments += "/reference:$(Join-Path $framework $assembly)"
}
foreach ($xaml in @('Theme.xaml', 'Panel.xaml', 'EdgeHandle.xaml', 'QuickPeek.xaml')) {
    $arguments += "/resource:$(Join-Path $source $xaml),SideNotes.$xaml"
}
$arguments += @(Get-ChildItem -LiteralPath $source -Filter '*.cs' -File | ForEach-Object { $_.FullName })

& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }
Write-Output $exe
