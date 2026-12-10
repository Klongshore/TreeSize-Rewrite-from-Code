# SpaceTree

_SpaceTree is a working name; a final name is still to be chosen._

A Windows desktop app that shows where the space on a drive goes: every folder and file, ranked by how much space it uses.

## Language

### Drives and scanning

**Volume**:
A drive being examined (a local disk, USB stick, network share or cloud-sync drive), recognised by its serial number rather than its current drive letter.
_Avoid_: Disk, partition, drive map

**Scan Root**:
The Volume or folder chosen as the top of the tree.
_Avoid_: Target, start folder, base path

**Scan**:
Building the size tree below a Scan Root.
_Avoid_: Crawl, index run

**Fast Scan**:
A Scan that reads the NTFS Master File Table directly; only possible on NTFS Volumes when running as administrator.
_Avoid_: MFT scan, quick scan

**Walk Scan**:
A Scan that lists the Volume folder by folder; works on any Volume, no admin rights needed.
_Avoid_: Slow scan, recursive scan, directory crawl

**Index**:
The saved result of the last Scan of a Volume, kept between runs.
_Avoid_: Cache, snapshot, database, disk map

**Catch-up**:
Bringing an Index up to date by reading only the changes the NTFS change journal recorded since the Index was saved.
_Avoid_: Incremental scan, delta scan, sync

**Stale**:
Describes results shown from an Index while the Scan or Catch-up that will update them is still running.
_Avoid_: Cached, old, outdated

**Refresh**:
Re-examining one folder (and everything below it) on user request.
_Avoid_: Rescan, reload

**Live Updates**:
Repeating a Catch-up every few seconds while SpaceTree is the active window, so the tree stays current without a Refresh.
_Avoid_: Watching, auto-refresh, sync

### Sizes

**Unreadable Folder**:
A folder the app was denied access to; its size is unknown, so every folder above it shows an "at least" total.
_Avoid_: Locked folder, protected folder, error folder

**Size on Disk**:
The space an item actually occupies on the Volume; the default sort key.
_Avoid_: Allocated size, physical size

**Logical Size**:
The length an item reports for itself, regardless of compression, sparseness or cloud-only status.
_Avoid_: File size, apparent size

**Item**:
A file or folder shown in the tree.
_Avoid_: Node, entry, object

**Link**:
A junction, symbolic link or extra hard link; never followed, and the space behind it is counted once per Volume.
_Avoid_: Shortcut, reparse point (in UI text)

### Finding space

**Filter**:
Showing only the Items whose names match a pattern, together with the folders above them; sizes stay the real sizes.
_Avoid_: Search, find, query

**File Type**:
The part of a file's name after its last dot, ignoring case; a file without one has "no extension". Folders have no File Type.
_Avoid_: Extension (in UI text), format, kind, category

**Largest Files**:
The files below the Scan Root ranked by Size on Disk, whatever folder they are in.
_Avoid_: Top files, biggest files, hogs

**Treemap**:
A picture of the tree in which every Item is a box whose area is its Size on Disk, nested inside its folder's box.
_Avoid_: Map, heat map, block view

### Actions

**Recycle**:
Moving an Item to the Windows Recycle Bin after the user confirms.
_Avoid_: Delete, trash, remove

**Permanent Delete**:
Removing an Item without the Recycle Bin, after the user confirms it can't be undone.
_Avoid_: Delete (on its own), erase, shred, purge
