# C# on .NET 10 with WPF

The app is built in C# on .NET 10 (the current long-term-support release; .NET 8 left support in November 2026) with WPF for the UI. Disk reading is the speed-critical part and runs equally fast from C# via direct Windows calls, while the UI is the bulk of the work and WPF is the most productive mature option for a large virtualised tree; it also fits the MSTest/Moq test tooling.

## Considered Options

- **C++ / Win32**: fastest possible, but much slower to build and test, for no gain where time is spent (the disk).
- **Rust + Windows UI library**: fast and safe, but its desktop UI options are less mature.
