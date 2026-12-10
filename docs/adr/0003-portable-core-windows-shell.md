# Platform-neutral Core, thin Windows-only layers

The code is split into a Core library (Item tree, sizes, sorting, Index file format, Catch-up logic) that targets plain .NET 10 and runs on any OS, plus Windows-only Scanner and WPF App projects kept as thin as possible. Most logic is then tested quickly anywhere, including Linux cloud sessions and CI, while the Windows-only parts are tested on a Windows GitHub Actions runner, which has admin rights and can create a test NTFS Volume.

## Consequences

- Core must not reference WPF or Windows-only APIs; Scanners feed it plain data.
- Fast Scan vs Walk Scan equivalence tests run only on the Windows runner.
