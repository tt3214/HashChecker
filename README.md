# Hash Checker

Checks that a downloaded file is genuine and undamaged by comparing its checksum with the published one.
Part of Windows Utility Hub. One small `.exe`, no installer, no administrator rights.

## Features
- SHA-256 (default), SHA-512, SHA-1 and MD5. SHA-1 and MD5 are labelled as weaker.
- Open a file by drag and drop, **Choose file…**, or as a command-line argument ("Open with").
- **Published checksum** is filled in automatically from a checksum file next to the download (`SHA256.txt`,
  `SHA256SUMS`, `<file>.sha256`, …) or from a checksum on the clipboard. Either way, the source is shown.
- Understands pasted text in many formats: a bare hash, `hash  file` lines, `SHA256: hash`, PowerShell
  `Get-FileHash` output, and hashes written in groups. The type is detected from the length and switched automatically.
- Clear verdict: **Match**, **No match** (with "do not open it" advice), or an incomplete checksum.
- Hashes in 1 MB blocks with a progress bar, so large files (ISOs) work. Changing the type cancels the running calculation.
- Shows only the file and folder name. The full path is in a tooltip.

## Privacy
Everything happens locally. No network access. The clipboard is read only when a file is opened,
and only short text that is a checksum is used.

## Build and test
```powershell
cd source; dotnet build -c Release       # bin\Release\net48\HashChecker.exe
cd ..\tests; dotnet run -c Release       # unit tests (official test vectors, parsing, checksum files)
dotnet run -c Release -- --live          # also checks every release in releases/ against its SHA256.txt
```

## Screenshots
Real: `WiFiConnect.exe` 1.0.0 with its `SHA256.txt` (match), and a copy with one changed byte (no match).

## Download and verify
- Download `HashChecker.exe` and `SHA256.txt` from the [latest release](https://github.com/tt3214/HashChecker/releases/latest).
- Check the file before running it: `(Get-FileHash .\HashChecker.exe -Algorithm SHA256).Hash` must equal the value in `SHA256.txt`.
- Or build it yourself from this source with the .NET SDK: `dotnet build source -c Release`, and run the tests with `dotnet run -c Release --project tests`.
- The exe is not code-signed yet, so Windows SmartScreen may warn on first run.

## Repository layout
- `source/`: the app. `tests/`: dependency-free test runner. `docs/`: testing notes. `assets/`: icon and screenshots.
- `shared/`: the window, theme and button code that every NeatExe tool compiles into its exe (an identical copy is in each tool's repository).

## More free Windows tools
Part of **[NeatExe](https://neatexe.com)**, a collection of free, portable Windows tools. See the [full list of tools](https://github.com/tt3214/windows-utility-hub), each open source with checksummed releases.

Tool page with download and checksum: https://neatexe.com/tools/hash-checker

## Licence
[MIT](LICENSE).
