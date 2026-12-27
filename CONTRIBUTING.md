# Contributing to DiskBill

**Never share `*.dbsnap` files or the `DiskBill.data` folder.** A snapshot can expose usernames, project names and private file paths. For bug reports and screenshots, use `--demo` or a small folder of invented files. Include the Windows version, filesystem, steps to reproduce and expected result. Check screenshots and console output for personal details.

## Build and test

Use PowerShell from the repository root on Windows with .NET Framework 4.8. Run the scanner tests on a local NTFS volume.

```powershell
.\build.ps1
.\test.ps1
```

Keep changes compatible with the bundled C# 5 compiler. Add regression cases to the matching test in `tests/`. For UI changes, check both `--demo --en` and `--demo --zh` and try a narrow window.

## Where to make a change

- `src/Scanner.cs` reads directory metadata into the `Snapshot` model in `src/Model.cs`. Keep scanning read-only. Test cancellation, hard links, skipped directories and long Unicode paths.
- `src/History.cs` stores snapshots beside the executable. See the [format and retention rules](docs/FORMAT.md). Exercise failed writes and damaged files in an isolated test directory.
- `src/Analysis.cs` compares snapshots in memory. Test moves, replacements and changes in visibility. The UI uses these reports for growth, shrinkage and current usage.

## Add a recognition rule

1. In `Analysis.cs`, reuse an `Origin` or supply fixed Chinese and English labels for the group and category. Keep personal names and path fragments out of labels.
2. In `IdentifyDirectory`, match complete path components. Rules run in order. Put a distinctive app directory before a broad folder such as `Documents`. Use `IdentifyFile` for filename or extension fallbacks.
3. Add synthetic cases to `tests/AnalysisTest.cs`. Cover a positive match, a similar unrelated name, a competing parent rule and both languages. For example, an archive inside a recognized browser profile should stay in the browser group.

These labels describe where a file was found. A path alone cannot identify the process that wrote it. Please keep that distinction clear in UI text and reports.
