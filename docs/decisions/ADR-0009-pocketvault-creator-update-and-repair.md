# ADR-0009: Explicit Creator update and repair; quick access and responsive session work

Status: Accepted — 2026-09-07. Supersedes the clean-install-only promotion paragraph of ADR-0006.
PocketVault Creator itself removed by [ADR-0037](ADR-0037-desktop-instalado-sem-creator.md)
(2026-09-30) — retained as history.

The user explicitly requested updates of an existing portable installation. Creator offers
Install, Update, Repair or Blocked after inspecting the selected destination. InstallAsync
remains install-only; ApplyAsync requires an explicit assessment. Unknown folders are
blocked. An old Creator ownership GUID plus PocketVault.App.exe recognizes legacy installs.

The exact signed distribution manifest and detached signature are installed with the payload.
They reuse existing canonical serialization and pinned ECDSA verification. A separate unsigned
installed manifest would duplicate trust logic and cannot authorize deletions. Reserved
identity and .pvc-* paths cannot appear in a payload manifest. Windows case collisions,
reserved device names, alternate streams and file/directory collisions are rejected.

FileVersion compares installed EXE against source EXE, with DLL fallback. It is descriptive,
not a security decision. Equal version or identical authenticated manifest offers repair;
pending recovery always offers update. Unknown versions offer update. Downgrade needs a
checkbox and is checked again by the writer. The legacy 1.0.0.0 version is reported literally.

No trusted installed identity means overwrite only new signed payload paths and delete
nothing. A trusted old identity permits removal only of obsolete paths it lists. Repair
only replaces missing/damaged payload files and never removes extras. Empty old directories
are deliberately retained. Runtime data/, backups/, config/, logs/, tmp/ are never traversed,
read, copied or modified. Only signed payload sizes are measured; legacy size is unknown (0).

Source identity and hashes are rechecked at write time. The drive is re-assessed and its
free space re-probed. Required additional free bytes cover staged changes, both identities,
temporary metadata and 64 MiB reserve; existing payload is not counted twice. Overflow fails
closed. A FileShare.None operation lock prevents two Creator processes from writing together.
Affected files and metadata are probed before mutation; running/locked files refuse update.
The lock file at the drive root is retained and contains no secrets.

Paths are checked for reparse points at every ancestor before use. Lexical containment alone
is not a symlink firewall. Staging uses CreateNew, WriteThrough, hashes, and an ownership GUID.
Installation promotes a complete directory; update/repair uses per-file File.Move(overwrite:
true), then removes authorized obsolete files. All entry-point checks for fresh installation
occur before promotion. Cancellation is accepted before promotion, not during it.

Before changing payload, a prepared .pvc-recovery directory with ownership marker and a copy
of the trusted old signed pair is promoted inside the installation. New identity is committed
last. If interrupted between manifest/signature replacements, the reader can authenticate the
recovery pair. Recovery files cannot independently authorize paths: signatures and path policy
are checked again. Reexecution re-stages and converges. Cleanup only removes owned staging
trees with no reparse points and known recovery metadata; unknown recovery extras are retained.

A crash before promotion leaves the installation unchanged. A crash during promotion may
leave mixed application binaries or a partial identity; rerun the same or a newer trusted
Creator. No rollback or atomic update on exFAT is promised. Physical removal/power loss can
corrupt the filesystem, including unrelated data; logical path isolation is not a guarantee
against physical corruption. Normal failure after mutation returns DestinationWasModified and
no launch path. The Creator never receives a vault password, VEK or database handle.

The new 2026-09 public key is pinned alongside the 2026-01 public key. The new private key is
non-exportable in the Windows user certificate store and never enters the repository/payload.
The first real update normally has no old installed manifest and therefore leaves stale files.

The application replaces Passwords/Favorites navigation with Acesso rápido: all non-password
card projections, favorites first, local filters, and a shared modal editor. Secrets are cleared
on close/lock. Awaited session callbacks run on the thread pool while retaining the session
gate and coordinator registration, so synchronous SQLite work cannot block the Dispatcher.
No KDF, cryptographic format, SQLite journaling or synchronous=FULL setting changes.

Validation: synthetic signed distributions, interruption checkpoints, held handles, concurrent
Creator operations, invalid identity/source, repair timestamps, runtime preservation, UI renders,
delayed loading and a Dispatcher heartbeat during a synthetic 350ms synchronous write. Physical
two-pen exFAT update/repair and clean-machine validation remain release acceptance gates.
