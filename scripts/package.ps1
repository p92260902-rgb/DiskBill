#requires -Version 5.1
# Creates release archives only from explicitly named public files. Never zip a working directory.
[CmdletBinding()]
param([switch] $UseExistingBuild)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root=Split-Path -Parent $PSScriptRoot
$out=Join-Path $root 'releases'
[void][IO.Directory]::CreateDirectory($out)
if (!$UseExistingBuild) { & (Join-Path $root 'build.ps1') }
$src=@(
 '.gitignore','.gitattributes','LICENSE','README.md','README.zh-CN.md','CHANGELOG.md',
 'CONTRIBUTING.md','build.ps1','test.ps1',
 '.github/workflows/windows.yml','.github/ISSUE_TEMPLATE/app-rule.md','.github/ISSUE_TEMPLATE/bug.md',
 'docs/FORMAT.md','docs/demo.gif','docs/demo-zh.gif',
 'scripts/icon.ps1','scripts/demo.ps1','scripts/package.ps1',
 'src/App.cs','src/App.manifest','src/Analysis.cs','src/Dashboard.cs','src/Demo.cs','src/Dialogs.cs',
 'src/DiskBill.ico','src/History.cs','src/MainWindow.cs','src/Model.cs','src/Receipt.cs','src/Scanner.cs',
 'src/Theme.xaml','src/Ui.cs','src/Watch.cs',
 'tests/AnalysisTest.cs','tests/HistoryTest.cs','tests/Inspect.cs','tests/ScannerTest.cs','tests/UiTest.cs'
)
$bundles=[ordered]@{
 'DiskBill-v0.1.0-win-x64.zip'=@('dist/DiskBill.exe','LICENSE','README.md','README.zh-CN.md','CHANGELOG.md','docs/demo.gif','docs/demo-zh.gif','docs/FORMAT.md','CONTRIBUTING.md')
 'DiskBill-v0.1.0-source.zip'=$src
}
$hashes=@()
foreach ($name in $bundles.Keys) {
    $file=Join-Path $out $name
    $stream=[IO.File]::Create($file)
    try {
        $zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$true)
        try {
            foreach ($rel in $bundles[$name]) {
                $from=Join-Path $root $rel
                $entry=$rel -replace '^dist/',''
                if ($name.EndsWith('source.zip')) { $entry='DiskBill/'+$entry }
                if ((Get-Item -LiteralPath $from -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                    throw "Refusing linked input $rel"
                }
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$from,$entry)
            }
        } finally { $zip.Dispose() }
    } finally { $stream.Dispose() }
    $hashes+=((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()+'  '+$name)
}
[IO.File]::WriteAllLines((Join-Path $out 'SHA256SUMS.txt'),[string[]]$hashes,[Text.Encoding]::ASCII)
$hashes
