# SpaceTree

_SpaceTree is a working name; a final name is still to be chosen._

A Windows desktop app that shows where the space on a drive goes: every folder and file below a chosen Volume or folder, as a tree ranked by how much space each Item uses. It is a from-scratch rewrite of the idea behind TreeSize.

## Features

- Pick a drive (or a folder, or pass a path on the command line) and watch the tree fill in live while it is scanned.
- Sort by Size on Disk (default), Logical Size, Name, percent of parent, file or folder count, or date modified; folder totals update as results arrive.
- Unreadable folders are marked and every folder above them shows an "at least" total.
- Reopens the last Volume instantly from its saved Index (shown as Stale) and brings it up to date in the background.
- Multi-select, Refresh of one folder, Copy path, Recycle (to the Recycle Bin only, never a permanent delete) and the full Windows right-click menu.
- Hard links are counted once; cloud-only files, compressed and sparse files are handled; folder links are never followed.

## How scanning and the Index work

A **Walk Scan** lists the Volume folder by folder and works everywhere with no special rights. When the app runs as administrator on a local NTFS Volume it uses a **Fast Scan** instead, which reads the NTFS Master File Table directly and falls back to a Walk Scan if the raw read fails (a "Restart as administrator" banner offers this). After every completed Scan the tree is saved as that Volume's **Index** (one file per Volume under `%LOCALAPPDATA%\SpaceTree\Indexes`, deleted after 90 days unused). On the next launch the Index is shown immediately as Stale; on NTFS as administrator a **Catch-up** then replays only the changes recorded in the NTFS change journal since the Index was saved, and otherwise a background Walk Scan replaces it. Details and vocabulary are in [CONTEXT.md](CONTEXT.md).

## Build, test and run (Windows)

You need the .NET 10 SDK (the exact version is pinned in `global.json`).

```powershell
dotnet build SpaceTree.slnx                  # warnings are errors
dotnet test tests/SpaceTree.Core.Tests/SpaceTree.Core.Tests.csproj --filter "TestCategory!=Performance"
dotnet test SpaceTree.slnx --filter "TestCategory!=NtfsVolume&TestCategory!=Performance"
dotnet run --project src/SpaceTree.App       # optionally: -- D:\Some\Folder
```

`SpaceTree.Core` is portable and builds and tests on Linux and macOS too; the WPF app and the scanners need Windows to run. Tests in the `NtfsVolume` category need a scratch NTFS volume (set `SPACETREE_TEST_VOLUME`, e.g. `T:\`, and run as administrator); the `Performance` category holds the large-tree timing tests. CI (`.github/workflows/ci.yml`) runs a Linux job, a Windows job and a performance job.

`SpaceTree.exe --self-test` exits 0 when the packaged app starts and its parts load; the release workflow uses it.

## Publish and release

A release is a tag. Push `v<major>.<minor>.<patch>` (optionally with a `-prerelease` suffix):

```powershell
git tag v0.1.0
git push origin v0.1.0
```

The `Release` workflow builds and tests, publishes one self-contained single-file `.exe` for `win-x64` and one for `win-arm64`, checks the version is stamped, self-tests the x64 build in an empty folder and attaches both files to a GitHub Release. Running the workflow by hand (`workflow_dispatch`) does everything except release. To publish locally:

```powershell
dotnet publish src/SpaceTree.App -c Release -r win-x64 -p:Version=0.1.0 -o out/win-x64
```

## Where to read more

- [CONTEXT.md](CONTEXT.md): the glossary (Volume, Scan Root, Index, Catch-up, Stale, ...). Use these words.
- [docs/adr](docs/adr): decisions: C# / .NET 10 / WPF, Fast Scan with Walk Scan fallback, portable Core with a Windows shell.
- [Spec issue #4](https://github.com/Klongshore/TreeSize-Rewrite-from-Code/issues/4): the full v1 specification and its tickets.
