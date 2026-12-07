# KUDURESCUE

Get deleted files back on Windows (NTFS, FAT32, exFAT, Mac OS Extended, Deep scan, disk images, drives with no letter,
Previous Versions).
Part of the KUDU family of free, open-source (MIT) Windows apps by Azeem Bukhari.

## Working with Azeem (the owner)

- **Branches:** work on `main` and push to `main`. Ask before creating any other branch.
- **New features:** first say what you understood, and ask your doubts and suggestions, one question at a time.
  Only start building when Azeem says "build".
- **Look:** keep the app's current look. No redesigns unless asked.
- **About window credit:** "Made by Azeem, with Claude and ♥" (the heart in the accent colour). Keep it.
- **Commits:** author `Azeem Bukhari <12558389+azeembukhariprivate@users.noreply.github.com>`. Clear messages that say
  what changed and why. Don't put AI model names or versions in commits, code or docs.
- **Words:** the app's text, README and release notes use plain everyday words, not technical jargon.
- **Before pushing:** build and run the tests locally, and re-read the diff. After pushing, watch the GitHub Actions
  build until it's green; fix failures, never skip or disable a test to get green.

## How the app is built

- .NET Framework 4.8 WPF app. The screens are built in C# (no XAML compiler); the themes (`Themes/Light.xaml`,
  `Dark.xaml`, `Styles.xaml`) are XAML loaded at startup as embedded resources, using resource keys such as `Accent`,
  `Text`, `SurfaceBg`. Use the helpers in `Controls/Ui.cs` and existing keys rather than hard-coded colours.
- It builds with the plain .NET SDK on any OS (Microsoft.NETFramework.ReferenceAssemblies); it runs on Windows 10/11.
- Logic that doesn't need Windows lives in `Core/` and is tested by `tests/KUDURESCUE.Tests` (a .NET 8 console program).
- `KUDURESCUE.exe --self-test` drives the real app on Windows (GitHub Actions runs it, keeping screenshots of every window as
  a build download). Add a self-test step for new screens and features.
- Settings live in `HKEY_CURRENT_USER\Software\KUDURESCUE`; a portable copy (1.9: `KUDURESCUE.portable` next to the exe,
  put in the portable zip by the workflow) keeps them in `Data\settings.txt` and its files in `Data\` (shared
  `Core/Portable.cs`: `SettingsStore`, `Portable.Place`; its first start brings this PC's settings and files, leaving
  out `AppInfo.PortableLeaveOut`: nothing; it keeps no other files). The Inno Setup installer
  (`installer/KUDURESCUE.iss`) installs per user, without administrator rights.

```
dotnet run --project tests/KUDURESCUE.Tests -c Release
dotnet build src/KUDURESCUE/KUDURESCUE.csproj -c Release -o out/KUDURESCUE
out\KUDURESCUE\KUDURESCUE.exe --self-test        (Windows only; needs administrator rights)
```

## Preview and repair (1.5)

- Scans record where a partly whole file's clusters are now used by other files (`FoundFile.Damaged`, start/length pairs
  from `QuickScan.DamagedParts`; null in scans saved before 1.5).
- `Core/Repair.cs`: JPEG (closed where the damage starts; the header must be whole) and PNG (the rows before the damage,
  the rest grey, written again); `Core/RepairOffice.cs`: .docx/.xlsx/.pptx parts found by their own headers and checked by
  CRC, the package put together again (links to lost parts removed, lost pictures grey, a damaged document keeps its text,
  damaged sheets their whole rows, lost slides/sheets left out). `Recovery.RepairCopy` writes "name (repaired).ext" next to
  the file as found; `Views/Repaired.Polish` saves a repaired JPEG again through Windows' reader.
- `Core/Previews.cs`: `FoundStream` reads a found file in place from any position (no copy anywhere); `MediaInfo` (MP3, M4A/MP4,
  FLAC, WAV, Ogg/Opus) and `OfficeText`. `Views/RichPreview.cs`: a still from a video (Media Foundation, from memory) and the
  first page of a PDF (Windows' PDF reader, via Microsoft.Windows.SDK.Contracts). Previews never write to any drive.

## Mac drives and drives with no letter (1.7)

- `Core/HfsPlus.cs`: Mac OS Extended (HFS+/HFSX, big-endian). Deleted files come from catalog leaf nodes the node map
  marks unused and from copies of leaf nodes in the journal (512-byte steps); the latest record per file ID wins, files
  still in the catalog never count, folders are named from live then old records. Data from the record's 8 extents, then
  extents records (overflow file and old copies), else a missing run and a note. Files the Mac keeps compressed, hard
  links and symlinks are left out. `IFreeSpace` from the allocation file, so Deep scan searches only free blocks.
- APFS is recognised (`HfsPlusVolume.LooksApfs`) and sent to Deep scan (`DriveImages.Apfs`); GPT partition names are shown.
- `Core/HfsPlusSample.cs` builds a journaled Mac drive with deleted files for the tests and the self-test (Mac drives
  can't be made on Windows); hfsprogs' `fsck.hfsplus -n` accepts it apart from the unused node kept on purpose. The tests
  also read dfvfs' real HFS+, APFS and GPT images (`tests/KUDURESCUE.Tests/Samples.cs`, SHA-256 pinned, `samples-cache`
  never committed).
- `Core/Disks.cs`: every `\\.\PhysicalDriveN` with its make, size and the letters on it (IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS);
  "Drives with no letter…" (`MainWindow.OpenDisk`, admin, `--disks` after restarting) opens one through `OpenImage` like
  an image (`DriveImages.OpenFile` knows disk paths, `VolumeDevice.OpenPath`). When a whole disk is scanned, no folder on
  any of its drives can be saved to (`Disks.IsOnDisk`, `ResultsView` `_scannedDisk`; unknown local places count as on it).

## Command line for scripts (1.8)

`Core/Commands.cs`: `--drives` (`Drives.List`, `Disks.List`); `--find <drive, image or saved scan>` (`--deep`, `--kind`,
`--name` (a part or a * ? pattern, `NamePattern`), `--partition` (asked for when an image or disk holds several),
`--csv`, `--save`) runs a `QuickScan` to the end and lists `ChanceText`, size, deleted day and path; `--recover ... --to`
(`--partial`, `--no-folders`) runs `Recovery.Run` on the files that can come back (from a saved scan when given: its
fingerprint must match, Previous Versions scans are left to the window). Drives and disks need administrator rights
(`NeedAdmin`). `NotOnTheDrive` refuses `--to`, `--csv` and `--save` on the drive or disk being read, first from the
command line itself (`Named`, before anything is opened), then from what was opened. `DeepVolume.Open` (moved from the
window) is shared. Exit 0 found/all recovered, 1 none/some not, 2 wrong command line, 3 couldn't. The window's own
`--scan`, `--open`, `--drive`, `--disks` are untouched. Built on the shared `ScriptArgs`/`ScriptOutput` (kudu-common's
`Core/Scripting.cs`); `Program.Main` runs it first, with `Commands.Polish = Repaired.Polish`. `cli/` is kudu-common's
console helper, built in the workflow as `KUDURESCUE.com` and tried from PowerShell and a batch file. Output stays in
English.

## Other languages (1.4)

The shared `Lang`/`LangUi` (kudu-common) put each window into the chosen language as it's shown. The results list is drawn
from a template, so `FileKinds.Label`, `ChanceLabel` and `ChanceExplained` call `Lang.T` in code, and a file's notes are
whole sentences (`Fat.AddNote`) translated one by one. Texts are in `src/KUDURESCUE/Lang/<code>.txt`, made and checked
with kudu-common's `tools/lang.py`; when adding or changing a text, add it to every language file.

## Shared code (kudu-common)

The files listed in `.kudu-common` (the look and controls in `Controls/`, `Core/Admin.cs`, `AppInfo.cs`, `Args.cs`,
`ThemeManager.cs`, `Unelevated.cs`, `UpdateChecker.cs`, `Views/Dialogs.cs`, `Views/Screenshots.cs`, ...) are copied from
[kudu-common](https://github.com/azeembukhariprivate/kudu-common) and start with a comment saying so.
**Don't edit them here**: change them in kudu-common, then run `python sync.py ../kudurescue` there and commit both repos.
The build fails when a copy differs from kudu-common. App-specific details go in `Core/AppDetails.cs`.

## Releasing

1. Raise `<Version>` in `src/KUDURESCUE/KUDURESCUE.csproj` (and `MyAppVersion` in `installer/KUDURESCUE.iss`).
2. Commit and push to `main`.
3. GitHub Actions (`.github/workflows/build.yml`, Windows) tests and builds the app. When no release exists yet for that
   version it creates the `v` tag and publishes the installer and portable zip on the Releases page, plus a copy named
   `KUDURESCUE-setup.exe` that the README's download button links to (`releases/latest/download/KUDURESCUE-setup.exe`).
   Pushes that keep the same version only build.

## Special rule

- Recovery must never write to the drive being recovered from. Keep the checks that block saving to it.
