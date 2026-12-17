# ADR-0016: Emergency lock on volume loss, separate from normal shutdown

Status: Accepted. Superseded by [ADR-0037](ADR-0037-desktop-instalado-sem-creator.md) (2026-09-30):
the Desktop is no longer portable, so volume-loss detection and this whole emergency-lock trigger
are removed — retained as history. Manual and inactivity lock are unaffected.

## Context

`docs/shutdown-lifecycle.md` guaranteed one thing — an orderly `Sair` — and said plainly that
"process kill, physical USB removal, operating-system termination and power loss cannot run
the drain sequence and remain outside that guarantee".

The code did not agree with the document. Both removal signals, the `WM_DEVICECHANGE` /
`DBT_DEVICEREMOVECOMPLETE` hook and the periodic base-directory probe, called
`ExitApplication`, which ran exactly the drain sequence the document excluded:

1. `BeginShutdown` cancels **non-essential** operations only.
2. `WaitForDrainAsync` waits for every admitted operation, with no deadline and no token.
3. Only then is the session released and the VEK zeroed.

Every write is classified `Critical`, so nothing that mattered was cancelled. A CSV import can
hold the drain for minutes, as that same document states. The result: after the pen was pulled,
the vault encryption key stayed in the RAM of a computer the pen had left, for as long as an
operation targeting a device that no longer exists took to fail — a duration nobody bounded.

`VaultSession.LockAsync` compounded it. It cancelled its token and then awaited the operation
gate before disposing the key. Cancellation does not interrupt a blocking native SQLite call,
and Windows storage I/O against a removed volume can take seconds to tens of seconds to return
an error. The gate, meant to serialise operations, had become the thing standing between a
removal and an erased key.

## Decision

Volume loss gets its own path with its own contract, not a flag inside the existing one.

**Phase 0 — revoke.** Synchronous, allocation-light, no `await`, no gate, no file system, and
callable from whichever thread noticed. It revokes the session (zeroing the VEK), revokes any
pending second-factor session, clears an owned clipboard value best-effort, and revokes TOTP
verification. Nothing in this phase can be delayed by work already running.

**Phase 1 — shut down.** Dispatched afterwards. Detaches the interface's references, then
drains with a **2-second** deadline, releases services and calls `Shutdown()`. Failures here
are caught and dropped: the secrets are already gone.

**Phase 2 — watchdog.** Armed at the start of phase 0 on a thread-pool timer, so it fires even
if the UI thread is no longer able to run anything. If the process is still alive **5 seconds**
after the removal, it ends it.

A user-requested exit is unchanged and keeps its existing guarantee: no deadline, admitted
critical work runs to completion. That is the right behaviour when the user asks to close and
the destination of the pending write still exists.

### Ordering inside revocation

`VaultSession.Revoke` writes the state flag, zeroes the key, and cancels the token — in that
order, deliberately. `CancellationTokenSource.Cancel()` runs registered callbacks inline on the
calling thread, so a slow or throwing callback placed before the zeroing would sit in front of
the one step that must not wait. Cancelling is a courtesy to whoever is waiting; clearing the
key is the obligation.

The operation gate is not taken. Swapping the buffer reference is atomic and idempotent, and an
operation holding the gate must never be able to keep the key alive by holding it longer.

### The barrier that makes immediate zeroing safe

Zeroing alone is not sufficient, and treating it as sufficient would have been worse than the
problem. An operation that already obtained `access.VaultKey` holds a `ReadOnlySpan<byte>` over
the buffer. That span stays valid after the array is cleared — the GC keeps the array alive for
as long as the span exists — and silently starts reading zeros. Left alone, an in-flight save
would encrypt under a zero key and store an envelope nobody could ever decrypt: corruption of a
record, which is worse than losing the write.

So `VaultAccess` carries a revocation flag, written before the buffer is cleared, and exposes
`ThrowIfRevoked()`. `VaultService` asks it immediately before every persistence call it makes.
Cancellation alone could not have covered this: `ImportEntriesAsync` deliberately commits each
batch with `CancellationToken.None` so a commit is never torn in half, so the explicit barrier
is what stops a batch, and it is checked inside `FlushAsync` rather than left to the caller.

### Exactly how far the barrier reaches

Stating this precisely matters more than stating it strongly, so the guarantee is not read as
wider than it is.

**Entry and header writes, through `VaultService`** — create, update, delete, import batches and
the master-password rewrap — carry the explicit `ThrowIfRevoked()` barrier immediately before
persisting. This is the invariant the concurrency tests exercise.

**Session-bound security-metadata writes, through `VaultSecurityService`** — auto-lock settings
and TOTP enrolment/removal pass `VaultAccess` to SQLite. After the metadata statement and
immediately before `CommitAsync`, SQLite calls `ThrowIfRevoked()`. A revocation before that
barrier aborts the transaction; a synchronous commit that has already started remains
non-cancellable. Creation/recovery and FIDO paths that do not run under a durable session still
use the legacy repository overload, without this session barrier. The synthetic provider-level
regression covers TOTP enrolment revoked while the repository is blocked before the barrier;
it does not claim that revocation can interrupt an already-started commit.

The session-bound TOTP enrolment and settings writers clear their temporary key copies after
reading private metadata and before the access-bound write. TOTP verification and recovery
creation retain separate read/create paths with their own zeroing behavior; those paths do not
write session-bound security metadata.

**Security-metadata writes, through `VaultSecurityService`** — auto-lock settings, TOTP
enrolment and removal, FIDO factors — do **not** carry that barrier. They are protected by the
session cancellation token, which `Revoke()` cancels. In the current SQLite provider,
`DbTransaction.CommitAsync` checks the token on entry and then runs the synchronous commit; it
cannot interrupt a commit that has already started. The effective ordering between revocation
and a concurrent commit has not been demonstrated with a provider-level concurrency test, so
this token must not be treated as an equivalent to the explicit barrier or as proof that a
commit cannot finish after revocation.

The reason for the difference is mechanical, not principled: `VaultSecurityService` takes
`ReadOnlyMemory<byte> vaultKey` rather than the `VaultAccess` that owns it, so there is no
revocation state at that boundary to consult. **Passing `VaultAccess` down into
`VaultSecurityService`, so the same barrier covers those paths and the key copy disappears
entirely, is future work. It is not implemented and must not be described as such.**

Until it is, every caller that copies key material out of `VaultAccess` clears its copy in a
`finally`, on success and on failure alike. There are five such sites: two in
`VaultSecuritySettingsStore`, one in `SessionTotpService.ConfirmEnrolmentAsync`, one in
`SessionTotpService.VerifyAsync`, and one in `MfaVaultService.CreateWithRecoveryAsync`. A copy
is precisely what revocation cannot reach — zeroing the session's `SensitiveBuffer` does
nothing to an array carved out of it — so an unzeroed copy is a VEK the emergency path silently
misses, and none of them was being cleared before this change.

### `Critical` means something different in an emergency

It no longer means "has the right to finish". It means "is not cancelled by a decision of the
interface". When the volume is gone the destination of the write is gone; letting the operation
"finish" is a fiction paid for in key residency. An interrupted write fails closed: the
transaction does not commit, SQLite rolls back through the journal, and recovery happens on the
next open. An import loses at most the batch in flight, exactly as ADR-0008 already documented.

### Termination is an interface

Real termination lives behind `IProcessTerminator`, with `EnvironmentProcessTerminator` in
production. Tests arm a short deadline against a recorder and assert what was requested; no test
can end the test host. `Environment.Exit` and not `Environment.FailFast`: FailFast asks Windows
for a crash dump, and a dump of this process is one of the things the emergency path exists to
avoid.

## Consequences

Removal now zeroes the key in microseconds instead of after an unbounded drain, and the process
is gone within five seconds whatever else happens. The cost is that a write in flight at the
moment of removal is refused rather than attempted — which is what should happen when its
destination has been physically disconnected.

## What this does not achieve

Recorded so the guarantee is not read as larger than it is.

- **Decrypted strings in the interface cannot be zeroed.** A password shown on screen is a .NET
  `string`: immutable, and released to the GC rather than cleared. Revoking the VEK does not
  erase it. This is the largest remaining gap and this ADR does not close it.
- **GC copies.** A compacting collection can move a `byte[]` and leave the original bytes in the
  freed region. Without a pinned allocation at the source, zeroing the current buffer does not
  reach copies the runtime made.
- **AES-GCM key schedule.** `new AesGcm(key)` copies the key inside CNG. The per-call `using`
  closes that window at the end of each operation, but a second copy exists during one.
- **Pagefile and hibernation.** Pages already written to the host's disk are not reached.
- **Crash dumps.** The distribution ships `createdump.exe`; dump generation must stay disabled.
- **Phase 0 may never run.** The executable lives on the volume that vanished. If the code is
  not resident, the process can fault before reaching it. `RuntimeHelpers.PrepareMethod` at
  startup narrows this window; it does not close it.
- **Detection is unchanged.** Without the Windows device event, the periodic probe can take up
  to five seconds to notice. This ADR makes the *reaction* immediate, not the *detection*.
- **No persistent marker.** The application cannot record "closed because the pen was removed":
  the only place to write it is the volume that just disappeared.
