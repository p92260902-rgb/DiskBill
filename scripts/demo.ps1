# Regenerate the README from actual WPF test renders with synthetic data only.
# Requires ffmpeg in PATH. Run .\test.ps1 -Ui first.
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$sample=Join-Path $root '.work\ui'
foreach($suffix in @('','-zh')) {
    $frames=@(
        "file 'dashboard$suffix.png'","duration 2.7",
        "file 'docker$suffix.png'","duration 2.4",
        "file 'shrank$suffix.png'","duration 2.0",
        "file 'watch-options$suffix.png'","duration 2.2",
        "file 'watch$suffix.png'","duration 2.2",
        "file 'watch$suffix.png'"
    )
    $playlist=Join-Path $sample "demo$suffix.txt"
    [IO.File]::WriteAllLines($playlist,[string[]]$frames,[Text.Encoding]::ASCII)
    $out=Join-Path $root "docs\demo$suffix.gif"
    & ffmpeg -loglevel error -y -f concat -safe 0 -i $playlist -filter_complex 'fps=5,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=none:diff_mode=rectangle' -loop 0 $out
    if ($LASTEXITCODE -ne 0) { throw 'GIF export failed' }
}
