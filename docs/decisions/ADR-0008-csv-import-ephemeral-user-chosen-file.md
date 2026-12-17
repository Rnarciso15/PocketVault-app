# ADR-0008: CSV import reads an ephemeral user-chosen file

Status: Accepted

PocketVault imports Google Password Manager and iCloud Passwords CSV exports. The user
selects the file in the operating system's own open dialog, so for the first time the
product accepts a path outside `AppContext.BaseDirectory`.

Security invariant 6 requires that persistent paths are children of
`AppContext.BaseDirectory` and forbids a fixed drive letter or user-profile directory.
That invariant governs where PocketVault *keeps* things. An imported CSV is not kept: it
is opened with `FileAccess.Read` and `FileShare.Read`, read once as a stream, and closed.
It is never written to, never copied, never re-opened, and neither the path nor the file
name is stored in the settings file, in the vault, in a recent-files list, or anywhere
else — nor logged, because the product still has no logger. Nothing derived from the path
is written under the base directory. The only durable effect of an import is new rows in
the vault database, which remains a child of the base directory. Invariant 6 is therefore
amended to say what it always meant: *persistent* paths are children of the base
directory, while an *ephemeral read-only input* chosen by the user through an operating
system dialog, for the duration of one operation, is not a persistent path.

The file picker is an interface, `ICsvFilePicker`, because it is an operating-system
boundary that no test can drive. The parser and the row mapper are concrete classes in
Core with no I/O, so they are tested against a `StringReader`.

Duplicates are skipped and counted, never merged or overwritten. The key is the URL host,
produced by the existing http(s)-only host rule, combined with the user name, compared
without case sensitivity. That rule previously lived as a private method inside the
session projection; it now lives once in Core as `WebsiteAddress`, because two copies
could drift apart and silently change which entries count as duplicates. A row whose URL
yields no host has no key and is always imported: two unrelated entries that merely share
a user name are not duplicates, and an import must never discard data. The key is recorded
when a row is mapped rather than after it is written, so duplicates inside a single file
are skipped too and no stale projection can be consulted mid-import.

The iCloud `OTPAuth` column is appended to the entry's notes under the fixed label
`TOTP (importado):`. Nothing is lost, the value is encrypted with everything else, and a
future TOTP feature can find and migrate these deterministically. A row whose notes would
exceed their bound once the code is appended is refused rather than truncated: silently
dropping a second factor is worse than naming the line that failed.

Writes are batched. Entries are encrypted one at a time, so plaintext for at most one
entry exists at any moment, exactly as for a single interactive save; the resulting
envelopes are ciphertext, and therefore safe to hold, and are written two hundred at a
time inside one connection and one transaction. This replaces one connection, one implicit
transaction and one flush per row with one per batch. `journal_mode=DELETE` and
`synchronous=FULL` are unchanged: once a batch shares a commit the flush cost is already
amortised, and weakening a durability setting named in the shutdown-lifecycle document
would trade a documented property for a rounding error. Cancellation is honoured between
batches and never passed into a commit, so an import is batch-atomic, not import-atomic; a
crash or a removed drive leaves every committed batch present and loses at most the batch
in flight. A validated backup is taken before the first write, from the view model rather
than inside the import, because the backup registers its own coordinator operation and the
session gate is not reentrant.

Import is admitted as its own critical operation, `VaultImport`, rather than reusing
`VaultWrite`. A normal shutdown drains admitted critical work; a single entry save drains
in milliseconds and an import can hold the drain for minutes, which is a different enough
shutdown characteristic to deserve its own row in the published operation table.

Rejected alternatives. **CsvHelper or another CSV package**: the dependency policy
requires recording purpose, native assets, maintenance posture, licence and
portable-publish impact for every dependency, and a third-party parser would not let us
zero the buffers it reads a password export into. **Copying the CSV into `tmp/` first**,
so that every read would sit under the base directory: that would create a file full of
plaintext passwords on the removable drive, which is strictly worse than reading the
user's own file in place, and unlike the original it genuinely would be a persistent path.
**Adding a TOTP field to `LoginEntry`**: that is a payload format change, which invariant 9
and ADR-0005 make into a migration with a validated encrypted backup, a schema version
bump and an editor surface, for data the user can already read in the notes; it is
deferred to a real TOTP feature. **Manual column mapping for unrecognised headers**: its
failure mode is a user mapping the password column onto notes, silently placing a secret
in a field the application renders in plain text, with nothing afterwards able to detect
it; an unrecognised header set fails closed instead. **Offering to delete the CSV after
import**: the threat model disclaims secure deletion on flash storage, so the product
would be making a promise it cannot keep. It tells the user to delete the file and
explains honestly what deleting does not guarantee.
