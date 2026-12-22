# Hash Checker: testing record

Only results that were actually observed are recorded here.

## Environment
| | |
|---|---|
| OS | Windows 11 Home 26H2 (build 26300) |
| Date | 2026-12-20 |

## Automated tests
`cd tests; dotnet run -c Release -- --live`: 27 passed, 0 failed.
- Official test vectors for "abc" (SHA-256, SHA-512, SHA-1, MD5) and the empty-file SHA-256.
- A 5.5 MB multi-block file matches a one-shot hash, and progress ends at 1. Cancellation. A file open in another program can still be read.
- Parsing: bare, `hash  file`, `SHA256:`, PowerShell output, grouped with spaces or colons, length detection,
  picking the right line from a list, rejection of non-hashes.
- Comparison: match regardless of case and surrounding text, one-character mismatch, empty, truncated.
- Checksum-file detection: `SHA256.txt`, `<file>.sha256`, lists for other files ignored.
- Live: all 5 published releases verified against their `SHA256.txt`.

## UI checks (real window, driven with Windows messages, 2026-12-20)
- [x] Opening `abc.txt` (no checksum file) → SHA-256 calculated, "Checksum calculated".
- [x] Pasting the MD5 of "abc" → type switched to MD5, recalculated, **Match**.
- [x] Pasting a wrong MD5 → **No match**. Pasting a truncated value → "does not look like a complete" warning.
- [x] Pasting `SHA256: <hash>` in capitals → switched back to SHA-256, **Match**.
- [x] Opening `WiFiConnect.exe` with its `SHA256.txt` → filled in automatically, **Match**. A copy with one changed byte → **No match**.
- Note: the test pasted with `WM_PASTE`. Setting text with `WM_SETTEXT` does not notify a multi-line text box (a documented Windows behaviour), but real typing and pasting do.

## Not yet tested
- [ ] Drag and drop with a mouse.
- [ ] A very large file (several GB) and cancelling halfway by switching type.
- [ ] Windows 10. High DPI (150 % and above).
