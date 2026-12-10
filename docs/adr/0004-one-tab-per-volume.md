# One tab per Volume, one Index per Volume

When SpaceTree shows several Volumes at once, each Volume gets exactly one tab, and opening another Scan Root on a Volume that already has a tab switches that tab rather than opening a second one. This keeps the existing rule of one Index per Volume: two tabs on the same Volume (say `C:\` and `C:\Users`) would otherwise overwrite each other's Index and fight over the same change journal position.

## Considered Options

- **One tab per Scan Root**, with one Index per Scan Root: more flexible, but Indexes multiply, Catch-up would have to update several Indexes for one journal, and a folder Index goes stale whenever its Volume's other tab runs.
- **One combined tree** under a "This PC" root: a single view across drives, but every Volume would scan, catch up and go Stale together, and per-Volume state (Filter, view pane) would have nowhere to live.
