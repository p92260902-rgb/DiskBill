# DiskBill snapshot format v1

**Never share or commit `*.dbsnap` files.** The header exposes the scan root and volume information. The compressed body contains full paths, filenames, sizes, file IDs and timestamps. DiskBill stores no file contents. Compression offers no confidentiality. The SHA-256 checks detect corruption and provide no proof of authorship.

## Storage and retention

The store is `DiskBill.data` beside the executable. A snapshot is named `diskbill-<id>.dbsnap`, where `<id>` is a lowercase GUID in 32-digit .NET `N` format. Pinning renames it to `diskbill-<id>.star.dbsnap`. The ID stays the same.

`History.Save` writes and flushes a new temporary file in the same directory, then renames it into place. After a successful save, the store keeps the new snapshot, the seven most recent other unpinned snapshots and all pinned snapshots for that root and volume serial. Unpinning makes a snapshot eligible for removal at the next rotation. Files that fail validation stay on disk.

`History.List` filters by normalized root, newest first, and reads only headers. Both volume serial and root matter when selecting a baseline. Loading, pinning and deleting check the stored identity and payload digest. The format is local to this app. Treat data from unknown sources as untrusted.

## Byte layout

All numbers are little-endian. Fields below appear in write order. `i32` and `i64` are signed, `u16` and `u32` are unsigned. Digests are 32 raw bytes each.

| Section | Fields |
| --- | --- |
| Prefix | 8 ASCII bytes `DBILSNAP`, version `i32` = 1, metadata byte length `i32` |
| Metadata | 16 bytes from `Guid.ToByteArray()`, root string, volume serial `u32`, scan start in UTC .NET ticks `i64`, free bytes `i64`, total bytes `i64`, file count `i32`, compressed byte length `i64`, SHA-256 of the compressed body |
| Header check | SHA-256 of just the metadata bytes |
| Body | One raw DEFLATE stream extending to the end of the file |

The root is a .NET `BinaryWriter.Write(string)` value with a 7-bit encoded UTF-8 byte count. Only drive roots retain a trailing backslash. Free and total values describe the entire volume and use `-1` when unavailable.

The decompressed stream contains these records in order.

1. Redundant hard links skipped `i32`, reparse points skipped `i32`, approximate flag `u8`, skipped path count `i32`.
2. One string per skipped path.
3. One record per file, using the count from metadata. Each record holds a directory string, filename string, file ID `i64` (zero when unavailable), allocated bytes `i64`, creation and last-write UTC FILETIMEs `i64` each.

Body strings use a `u16` count of UTF-16 code units followed by those units in little-endian order. An empty directory repeats the previous directory. The first file needs an explicit directory. The reader caps metadata at 100,000 bytes, strings at 32,767 code units, skipped paths at 1,000,000 and files at 20,000,000.

## Interpreting a report

The scan traverses a live filesystem. Files can change during the walk. The scanner skips reparse points and counts an NTFS file ID once across hard links. If stable IDs are unavailable, the scan is marked approximate.

Comparison pairs known IDs first and falls back to case-insensitive paths when an ID is missing. Moves contribute only the size change. Entries missing under a known coverage gap are excluded from inferred additions or removals. Unreadable areas and filesystem overhead can leave a gap between the visible total and the volume's free-space change.

The seven-day view sums current allocated bytes for files modified in the week ending at the scan time. It cannot measure bytes written during that week. Group totals include every counted change, while details retain up to 150 entries per direction per group.
