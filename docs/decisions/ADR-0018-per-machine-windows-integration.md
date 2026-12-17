# ADR-0018: Windows integration, per machine and by invitation

Status: Accepted. Superseded by [ADR-0037](ADR-0037-desktop-instalado-sem-creator.md) (2026-09-30):
a fixed install location has no volume/drive-letter to repair a shortcut against, so shortcut
creation moves to the MSI installer's standard mechanism. `SetCurrentProcessExplicitAppUserModelID`
(the "AppUserModelID is set regardless" section) is unaffected and keeps running on every start.

## Context

PocketVault runs from a pen. To open it, the user has to find the drive in Explorer and
double-click an executable — so in practice they had created two `.lnk` files by hand in their
Start Menu. Inspecting those shortcuts showed the problem plainly: with the pen unplugged,
`TargetPath` resolved to empty and the icon reference was `,0`. A shortcut pinned to `E:` is
already broken before the drive letter changes.

The request was to have the Creator do this automatically. The constraint that made it
interesting is that the letter is not stable — across computers, and sometimes on the same one.

There is a second constraint that matters more. A portable password manager's promise is that
plugging it into a computer leaves nothing behind. A Start Menu entry named after a password
manager, on a machine the user does not control, is exactly the kind of trace that promise
exists to avoid.

## Decision

### The integration is per machine, and never happens without being asked

A computer that has not answered the question gets nothing: no shortcut, no icon, no state file.
On first run, a bar offers to integrate, with three ways out — accept, dismiss for this session,
or record a refusal.

Dismissing writes nothing at all. Only the explicit "não perguntar aqui" writes a file, and the
file it writes contains a mode and a timestamp and nothing else. Saying no must not itself be a
trace, which is why declining and dismissing are two different actions rather than one.

### Repair, not indirection, for the drive letter

Two alternatives were rejected before this one.

A **local launcher** that finds the pen at run time would solve every case, including clicking
the shortcut with the pen unplugged. It costs either ~70 MB of self-contained runtime in
`%LocalAppData%`, or a framework-dependent binary that requires .NET on the host — and needing
.NET installed on the host is precisely what the portable build exists to avoid. A `.cmd` or
PowerShell launcher scanning volumes flashes a console and behaves like malware.

A **volume GUID path** (`\\?\Volume{…}`) is stable against the letter changing, but the shell
does not accept it as a shortcut target, and creating a mount point needs elevation.

So the shortcut records the absolute path the application is running from today, and is repaired
whenever that stops being true. The repair runs at startup from `AppContext.BaseDirectory`, which
means the shortcut becomes correct on any computer the moment PocketVault is launched once from
the pen.

Creating the shortcut through `IShellLink` while the pen is mounted also records the volume's
serial number inside the `.lnk`, and the shell's own link resolution uses it when the letter
changes. That is a free second chance, not something the design depends on.

### Repair may never create an integration

This is the invariant that keeps the two halves apart. `RepairAsync` runs unattended at every
start; if it were able to write a shortcut where no decision existed, the whole "never in
silence" rule would be one refactoring away from being false. It refuses unless a recorded
`Integrated` state is already present, and a test pins that for every other state.

### The icon is local, the target is not

`IconLocation` points at a copy in `%LocalAppData%\PocketVault`, not at the pen. This is what
keeps the search result showing the right name and mark while the pen is out — the failure the
user's hand-made shortcuts already had.

### AppUserModelID is set regardless

`SetCurrentProcessExplicitAppUserModelID` runs on every start, integrated or not. It writes
nothing anywhere and it is what makes a pinned button, a Start Menu entry and the running window
the same application to Windows. The same id is written into the shortcut.

### What is deliberately not done

No autostart, no file associations, no `pocketvault://` protocol handler, no context-menu
handler, no credential provider. Each needs either elevation or persistent machine state, and
none of them is worth the trace.

The Creator does not register itself. It lives wherever it was unzipped — often a Downloads
folder that gets cleaned — and a Start Menu entry pointing at a deleted Creator is worse than no
entry at all.

## Consequences

**Accepted limitation.** Clicking the Start Menu entry with the pen unplugged, or before the
first launch on a new computer, produces the shell's "shortcut unavailable" dialog. Closing that
gap requires the local launcher this ADR rejected. The Segurança page says so in plain words
rather than letting the user discover it.

**Two pens fight over one shortcut.** Running from a different pen is treated as a repair, so the
shortcut follows whichever installation was launched most recently. For a single-user portable
vault that is the useful behaviour; it is recorded here because it is a choice, not an oversight.

**Removal is exact and slightly wider than what was created.** `RemoveAsync` deletes the paths
recorded in the state file *and* the well-known names, so an integration whose state file was
deleted by hand can still be undone. The cost is that a `PocketVault.lnk` the user created
themselves is removed too — which is also what repair already overwrites.

**The state file is a whitelist, not a blacklist.** A test enumerates its properties against an
allowed set, so a field added later cannot quietly start describing the vault.
