#requires -Version 5.1
# Offline build using the C# compiler shipped with Windows .NET Framework 4.x.
[CmdletBinding()]
param(
    [string] $OutputPath,
    [ValidateSet('DiskBill', 'ScannerTest', 'AnalysisTest', 'HistoryTest', 'UiTest')]
    [string] $Target = 'DiskBill'
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'DiskBill requires 64-bit Windows with .NET Framework 4.8.'
}

$src = Join-Path $PSScriptRoot 'src'
$app = $Target -eq 'DiskBill'
$wpf = $app -or $Target -eq 'UiTest'
if (-not $OutputPath) {
    $folder = if ($app) { 'dist' } else { '.work\tests' }
    $OutputPath = Join-Path (Join-Path $PSScriptRoot $folder) "$Target.exe"
}
$out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
if ([IO.Path]::GetExtension($out) -ne '.exe') { throw 'OutputPath must be an .exe filename.' }
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($out))

$options = @(
    '/noconfig', '/nologo', '/langversion:5', '/codepage:65001', '/platform:x64',
    '/optimize+', '/warn:4', "/out:$out"
)
if ($app) {
    $options += '/target:winexe', '/main:DiskBill.App'
} else {
    $entry = if ($Target -eq 'ScannerTest') { 'ScannerTest' } else { "DiskBill.$Target" }
    $options += '/target:exe', "/main:$entry"
}

$refs = @('System', 'System.Core', 'System.IO.Compression')
if ($wpf) {
    $refs += @(
        'System.Xml', 'System.Xaml', 'System.Drawing', 'System.Windows.Forms',
        'WPF\WindowsBase', 'WPF\PresentationCore', 'WPF\PresentationFramework',
        'WPF\UIAutomationTypes', 'WPF\UIAutomationProvider', 'WPF\UIAutomationClient'
    )
    $options += "/resource:$src\Theme.xaml,Theme.xaml", "/win32manifest:$src\App.manifest"
    if (Test-Path -LiteralPath "$src\DiskBill.ico" -PathType Leaf) {
        $options += "/win32icon:$src\DiskBill.ico"
    }
    $files = @(Get-ChildItem -LiteralPath $src -Filter '*.cs' -File |
        Sort-Object -Property Name | ForEach-Object { $_.FullName })
} else {
    # Core tests build in isolation from the desktop UI and other entry points.
    $unit = $Target.Substring(0, $Target.Length - 4)
    $files = @("$src\Model.cs", "$src\$unit.cs")
}
if (-not $app) { $files += Join-Path $PSScriptRoot "tests\$Target.cs" }
foreach ($ref in $refs) { $options += "/reference:$framework\$ref.dll" }

& $compiler @options @files
if ($LASTEXITCODE -ne 0) { throw "Compilation of $Target failed (exit $LASTEXITCODE)." }
Write-Host "Built $out"
