# PocketVault Performance Harness

This executable is deliberately outside `PocketVault.slnx` and the normal publish.
It creates only synthetic vaults in a unique run directory and deletes that directory
when the run succeeds or fails. It never prints entry fields, passwords, vault paths,
keys or encrypted database contents.

Run from a built output or through the project:

```powershell
dotnet run --project tools/PocketVault.PerformanceHarness --configuration Release -- --target removable
dotnet run --project tools/PocketVault.PerformanceHarness --configuration Release -- --target local
dotnet run --project tools/PocketVault.PerformanceHarness --configuration Release -- --target removable --sizes 500
```

`--target removable` uses a folder below the harness executable, so the data follows
the volume containing the checkout. `--target local` uses a folder below the operating
system's temporary directory, keeping its paths short even when the checkout is deep.
The harness writes only aggregate timings, counts and memory diagnostics.
