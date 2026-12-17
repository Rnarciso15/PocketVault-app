# Normal shutdown and operation coordination

## Scope

`IApplicationOperationCoordinator` is the single application-wide admission and
drain boundary. It sits above `IVaultSession`; it never owns a VEK, never decides
whether a vault is locked, and does not replace the session operation gate.

This document guarantees only a normal `Sair` initiated by PocketVault. Process
kill, operating-system termination and power loss cannot run the drain sequence and
remain outside that guarantee.

Physical removal of the pen used to be in that list while the code sent it through
this very sequence. It now has a path of its own with a different contract, described
under "Emergency lock on volume loss" below and decided in ADR-0016.

## Single instance per vault

`SingleInstanceGuard` is the process-level counterpart of the coordinator's
operation-level admission boundary, and the two meet at exit: the guard is released in
`ExitApplication`'s `finally`, after the drain, so a second instance cannot open the vault
while the first is still draining it.

The scope is the vault path, not the application. Two pens are two vaults and must both be
able to open; one vault must never be opened twice, because that is two sessions, two
auto-lock timers disagreeing, and two SQLite connections contending for one file on
removable storage. The name is the SHA-256 of the normalised database path, and the objects
are a named mutex and a named auto-reset event — kernel objects, not files or registry keys,
which keeps the portability promise intact.

An instance that finds itself second does not open. It **cedes the foreground**
(`AllowSetForegroundWindow`) and then signals the event, so the running application can
raise its window. Windows refuses `SetForegroundWindow` to a process that is not in the
foreground, and without the cession the window returns behind everything else, unfocused —
indistinguishable, to the person looking at the screen, from an application that will not
open. The first instance registers its listener only after its window exists; a request
arriving during startup is not lost, because the event stays signalled until something waits
on it.

This is verified by `scripts/check-single-instance.ps1`, not by the test suite: what it
proves is the window manager granting or refusing the foreground, which needs two real
processes.

## Participating operations

| Operation | Classification | Exclusive group |
|---|---|---|
| Vault/search/backup/settings read | Non-essential; cancelled at shutdown | None |
| Vault creation | Critical | None |
| Entry create/update/delete | Critical | Serialized by `VaultSession` |
| CSV import | Critical | Serialized by `VaultSession` |
| Master-password change | Critical | Serialized by `VaultSession` |
| Settings replacement | Critical | Settings mutation |
| Backup creation | Critical | Vault backup mutation |
| Backup restore | Critical | Vault backup mutation |

Backup creation and restore therefore cannot overlap; two creates and two restores
are also serialized. Operations admitted before shutdown remain registered while
waiting for an exclusive group, so the drain cannot overtake queued critical work.

A CSV import is admitted as a single critical operation for its whole duration, which is
why it has its own row rather than reusing the entry-write one: a single save drains in
milliseconds, while an import can hold the drain for minutes, and a normal exit requested
during one waits for it to finish. The import commits in bounded batches and checks
cancellation only between them, so no commit is ever interrupted. It is therefore
batch-atomic, not import-atomic: a crash or a physically removed drive leaves every
committed batch present and loses at most the batch in flight. The validated backup taken
before the first write is the recovery path. See ADR-0008.

## Shutdown sequence

1. `BeginShutdown` atomically closes admission.
2. The coordinator cancels its shared token for non-essential operations.
3. `WaitForDrainAsync` waits for every admitted callback to return or throw.
4. The shutdown pipeline disposes the shell, which clears presentation secrets,
   clears an owned clipboard value and locks/disposes `VaultSession` and its VEK.
5. Remaining application services, including the storage monitor, are disposed.
6. Only after the pipeline task completes does WPF call `Shutdown()`.

Repeated shutdown requests return the same task and do not run disposal callbacks
again. Exceptions from an operation do not poison the coordinator: its registration
is released in `finally`, so shutdown can continue with controlled feature-level
error handling.

A user-requested exit passes no drain deadline, which is what keeps the guarantee
above: admitted critical work runs to completion, because the user asked to close and
the destination of the pending write still exists.

## Emergency lock on volume loss

**Removed 2026-10-01 (ADR-0016, superseded by ADR-0037): the Desktop is no longer portable, so
there is no removable volume to lose.** `EmergencyShutdownWatchdog`, `BaseDirectoryStorageMonitor`,
the `WM_DEVICECHANGE` hook and `ShellViewModel.EmergencyRevoke`/`CompleteEmergencyLockUi` are all
gone from the code; manual lock and lock by inactivity are unaffected. The section below is kept
as a record of the design that existed, not a description of current behaviour.

A removal inverts the sequence above. The reasoning is in ADR-0016; the shape is:

**Phase 0 — revoke.** Synchronous, on whichever thread noticed the removal, with no
`await`, no gate and no file-system access. `ShellViewModel.EmergencyRevoke` revokes
the session — which zeroes the VEK — revokes any pending second-factor session, clears
an owned clipboard value best-effort and revokes TOTP verification. Nothing running can
delay it, because it waits for nothing.

Neither signal is marshalled to the dispatcher before this runs. A busy or wedged UI
thread must not be able to postpone the zeroing, so phase 0 touches no bindable property
and raises no change notification.

**Phase 1 — shut down.** Dispatched afterwards. `CompleteEmergencyLockUi` drops the
references the interface still holds and reports why the vault closed, then the drain
runs with a **2-second** deadline before services are released and `Shutdown()` is
called. Two seconds because every pending write targets a device that no longer exists:
there is nothing useful waiting to happen, and the key those operations would have kept
alive is already gone. Failures in this phase are caught and dropped.

The 2 seconds are a **single budget shared by the three steps** — drain, release the
session, release the services — and not one deadline each. Three separate 2-second
deadlines would be six, and what is promised is that the emergency exit takes about two.
Each step is always *started*; the budget only decides whether it is waited for. This
matters more since documents exist: the longest operation used to be a key derivation,
and can now be a 250 MB import or a restore verification, over precisely the device that
just went away.

**Phase 1 does not run at all if the UI thread is wedged.** Everything after phase 0
goes through `Dispatcher.BeginInvoke`, so a dispatcher that cannot run anything means
`CompleteEmergencyLockUi`, the drain, the release steps and `Shutdown()` are all skipped,
and phase 2 does the whole job. Two consequences worth stating rather than discovering:

- **The clipboard gets one attempt, not two.** The best-effort clear in phase 0 runs on
  whichever thread noticed the removal, so it always happens; the second one, inside
  `ClipboardOwnershipService.DisposeAsync`, is reached only through the dispatcher. If
  the UI thread is stuck, a value another process was holding stays where it is until
  that process releases it. The user is told when the first attempt fails, and that
  message is the guarantee — not the retry.
- **Temporary-document cleanup does not run either.** It is dispatched too. A local copy
  can therefore remain on the computer after emergency termination, especially while an
  external application holds it open. The next startup/unlock retries cleanup; the file
  is no longer on the removed pen, but neither its local persistence nor physical erasure
  can be ruled out.

Neither is a gap in the secrets: the VEK is zeroed in phase 0, unconditionally, before
anything is dispatched.

**Phase 2 — watchdog.** `EmergencyShutdownWatchdog` is armed at the start of phase 0 on
a thread-pool timer, so it fires in the states where the UI thread can no longer run
anything. **5 seconds** after the removal it ends the process through `IProcessTerminator`.
That interface exists so the watchdog is testable: no test can terminate the test host.

### Why zeroing alone is not the whole guarantee

An operation that already holds `access.VaultKey` holds a span over the buffer. The span
survives the clear — the GC keeps the array alive while it exists — and starts reading
zeros. An in-flight save would then encrypt under a zero key and store an envelope nobody
could decrypt, which is worse than losing the write. `VaultAccess` therefore sets a
revocation flag *before* clearing, and `VaultService` calls `ThrowIfRevoked()` immediately
before every persistence call. `ImportEntriesAsync` commits batches with
`CancellationToken.None` by design, so cancellation could never have covered that path;
the explicit barrier does, inside `FlushAsync`.

In an emergency, `Critical` means "not cancelled by a decision of the interface", not
"has the right to finish". An interrupted write fails closed and is rolled back.

## Lock ordering

The permitted order is coordinator registration, optional exclusive-operation
gate, then `VaultSession` operation gate. The coordinator never holds its internal
state lock across an `await`. Shutdown drains coordinator registrations before it
calls session lock, so it never holds or waits for the session gate while waiting
for a registered operation that still needs that gate.

Normal manual/automatic lock remains a session concern. It revokes the session and then
waits for the operation gate; it does not begin application shutdown. Since ADR-0016 the
wait no longer guards the key — revocation has already zeroed it — only the teardown that
follows, so a lock that races a slow operation still leaves no key behind while it waits.

`VaultSession.Revoke` is the exception to the ordering above: it takes no gate at all. An
operation holding the gate must never be able to keep the key alive by holding it longer.

## Durable replacement and residual risk

Backup creation writes a same-directory temporary SQLite snapshot, flushes it,
validates SQLite integrity and the PocketVault header, then renames it to `.pvbak`.
Restore first copies and validates a replacement adjacent to the live database. If
a live database exists, a separate pre-restore snapshot is flushed, validated and
renamed before the validated replacement is moved over the database. Settings use
the same temporary, flush and rename pattern.

`File.Move(..., overwrite: true)` on the same volume is the narrowest replacement
primitive used by this release, but PocketVault does not claim crash-level atomicity
or durable USB-cache flush guarantees on exFAT. A kill, removal or power loss can
leave a temporary file or an indeterminate filesystem-level rename result. SQLite
rollback journaling, `synchronous=FULL`, validated pre-restore backups and startup
recovery hardening mitigate those cases; they are not guarantees of normal shutdown.

Argon2id UI-thread responsiveness is a separate performance/cancellation review and
is intentionally not implemented through this corruption-prevention gate.
