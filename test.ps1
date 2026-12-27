#requires -Version 5.1
# The default suites use generated fixtures. They never scan the user's drives.
[CmdletBinding()]
param(
    [switch] $Ui,
    [switch] $Million
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$suites = @('ScannerTest', 'AnalysisTest', 'HistoryTest')
if ($Ui) { $suites += 'UiTest' }

# These tests intentionally create their own fixtures under .work.
Push-Location -LiteralPath $PSScriptRoot
try {
    foreach ($suite in $suites) {
        $exe = Join-Path $PSScriptRoot ".work\tests\$suite.exe"
        & (Join-Path $PSScriptRoot 'build.ps1') -Target $suite -OutputPath $exe
        $arguments = @()
        if ($Million -and $suite -eq 'AnalysisTest') { $arguments += '--million' }
        & $exe @arguments
        if ($LASTEXITCODE -ne 0) { throw "$suite failed (exit $LASTEXITCODE)." }
    }
    Write-Host "Passed $($suites.Count) test suites."
} finally {
    Pop-Location
}
