# Fast Scan via the Master File Table, Walk Scan everywhere else

On NTFS Volumes, when running as administrator, the app reads the Master File Table directly and keeps the Index current with the NTFS change journal (Catch-up), rather than listing folders through the normal file APIs. Listing folders takes minutes on a large drive; reading the table takes seconds, and the journal makes later runs near-instant. Everywhere else (non-NTFS, no admin) the app falls back to a Walk Scan, where a saved Index cannot skip work, because a folder's date does not change when a file inside it grows.

## Consequences

- Two scanning paths must produce identical trees; tests should compare them on the same NTFS Volume.
- The app runs unelevated by default and offers "Restart as administrator for fast scan".
