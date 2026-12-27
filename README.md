# DiskBill

**A receipt for the disk space that disappeared.**

Windows x64 · Portable · English / [简体中文](README.zh-CN.md) · MIT

Your drive lost 10 GiB overnight. Was it Docker, a game update, or a single video? DiskBill compares two snapshots, groups the changes by likely source, and lets you open the exact file location.

![DiskBill demo with synthetic data. Inspect a Docker disk, check what shrank, and arm a one-shot rescan.](docs/demo.gif)

## Try it in a minute

1. Extract `DiskBill-v0.1.0-win-x64.zip` to a writable folder and run **DiskBill.exe**. You can also [build from source](#build-offline).
2. Click **Try demo** for a fictional 10.91 GiB mystery. Click **Docker** to see the two virtual disks behind the increase.
3. Exit the demo. Choose a drive or folder, then click **Take first snapshot**. Use **Scan again** after an install or update, or press **F5**.

**Missed the first scan?** The **Recent 7d** view ranks files modified in the week before the snapshot by their current allocated size. A 30 GiB file edited yesterday may have grown by just a few bytes. The view gives leads, not a historical delta.

## Catch a drop while you work

Choose a whole drive, take a snapshot, then click **Watch space**. Pick **256 MiB**, **1 GiB** or **5 GiB**. DiskBill checks free space every ten seconds against the latest snapshot. When the threshold is reached, it takes one more snapshot and stops watching. You can minimize the window. No service, scheduled task or sign-in is installed.

- **Grew / Shrank** keep both sides of the bill visible. A cache can grow by 5 GiB while a download disappears elsewhere.
- **Snapshots** compares the latest scan to your choice of baseline. Star the one you took before installing a game. Each location keeps eight unstarred snapshots plus your starred ones.
- **Save path-free receipt** exports a PNG with fixed app labels, totals, scan times and drive letter. Check those details before sharing. No usernames, filenames or folder paths are included.
- **Show file** selects an existing file in Explorer. DiskBill never offers a delete button for your scanned files.

## What the numbers mean

| Number | How to read it |
| --- | --- |
| Net disk | Difference in used capacity reported by the drive at the end of each scan |
| File growth and shrinkage | Changes in allocated bytes for files the scanner could account for |
| Unattributed | Net disk change minus visible file change. Permissions, filesystem metadata and changes during a live scan can all contribute |
| Folder total | Visible file change within that folder only. Moving something across the boundary counts as entering or leaving the folder |

On NTFS, DiskBill counts each file ID once, including hard links. Renaming or moving a file inside the scanned location adds no growth by itself. On other supported local volumes the app may fall back to matching paths. Reparse points are skipped. When access changes, known gaps are excluded from inferred additions and removals. File details keep up to 150 of the largest entries per group and direction.

**App attribution is a path-based estimate.** DiskBill cannot prove which process wrote a file or whether deleting it is safe. It reads directory metadata without opening file contents. Scans happen over time and can miss short-lived files.

## Privacy

No network calls or telemetry. **Keep `DiskBill.data` private.** Snapshots live next to the executable and contain file and folder names, IDs, sizes and times. They are compressed and unencrypted. Keep the app in your own writable folder, preferably outside the location being measured. Files saved on the measured drive, including snapshots, take up real space. If the folder cannot be written, the current result remains available in memory.

## Build offline

Use 64-bit Windows 10 or 11 with .NET Framework 4.8 and PowerShell. No SDK, NuGet packages or admin rights are required for a normal build.

```powershell
.\build.ps1
.\dist\DiskBill.exe --demo --en
.\test.ps1 -Ui -Million
```

The executable supports `--zh`, `--en` and `--demo`. For a single headless capture, the following command waits for completion. Exit code 0 means success. Open the same copy of DiskBill to inspect the saved snapshot.

```powershell
$p = Start-Process .\dist\DiskBill.exe -ArgumentList '--snapshot','C:\' -PassThru -Wait -WindowStyle Hidden
$p.ExitCode
```

See [contributing](CONTRIBUTING.md), the [snapshot format](docs/FORMAT.md) and the [MIT license](LICENSE). If DiskBill missed an app, a synthetic example of its folder structure makes a useful issue or first pull request.
