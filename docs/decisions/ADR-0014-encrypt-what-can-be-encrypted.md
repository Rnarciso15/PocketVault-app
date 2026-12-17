# ADR-0014: Encrypt the container metadata, and name what cannot be encrypted

Status: Accepted

## Context

The user asked whether everything was encrypted. Checking rather than answering
from memory produced a "no": entry **contents** are authenticated ciphertext, but
the **container** around them is not. Someone holding the drive without the master
password learns that a PocketVault vault exists, how many entries it holds, how
many times each one changed, that a second factor is enrolled and its shape, and
the auto-lock timeout.

None of that was a defect against the documented design — the design simply never
claimed otherwise. The user then stated that security is the priority and asked for
all of it closed.

## What cannot be encrypted, and why

`vault_header` holds the Argon2id algorithm and parameters, the salt, the Vault ID,
the format and schema versions, and the wrapped VEK. That is precisely what must be
read **before** any key exists. Encrypting it would require the key to obtain the
key.

This is the shape of the problem, not a shortcoming of this implementation. Every
password manager with a password-derived key has the same readable header. It is
recorded here so nobody later mistakes it for an oversight and "fixes" it.

The presence of the vault on the drive — folder and file names — is equally out of
reach. Hiding that is steganography, not encryption, and is not attempted.

## Decision

Four leaks close. Three are additive; one is not, and the difference decides how
they ship.

1. **Private metadata moves under the vault key.** A new envelope kind, `Private`,
   with its own `PrivateMetadata` purpose, carries what is only ever read after
   unlock: the TOTP shape, FIDO factor display names, and the auto-lock settings.
   `vault_security.metadata` keeps in the clear only what recovery needs before a
   VEK exists — the recovery salt, which is not a secret, and the generation.
2. **`config/security.json` stops existing.** Settings live inside that envelope.
   The application starts on defaults and adopts the vault's values at unlock,
   which costs nothing: auto-lock has no meaning while the vault is locked.
3. **Revisions become opaque.** The monotonic counter told an observer how many
   times each password had been edited. It is replaced by a random value per write.
   Optimistic concurrency compares exactly and never orders, so nothing depends on
   the sequence.
4. **Payloads are padded to size buckets.** A long note produced a large blob and
   the length gave it away. Padding happens inside the plaintext before encryption.

Hiding the **number of entries** is deliberately not in this decision. It cannot be
additive: decoy rows have to live in the same table as real entries, and a build that predates
them would read them as real passwords. Closing it means raising `format_version`, which is
authenticated input, and therefore re-encrypting the whole vault. That belongs in its own
decision record, not in this one.

## Why all four are additive

`schema_version` and `format_version` are authenticated input to every envelope.
ADR-0010 records what follows from that: raising either invalidates every existing
vault. So each change here had to be checked against it rather than assumed.

- The private envelope is a nullable field on the security metadata, exactly as
  `TotpEnvelope` already is. An older vault reads it as absent.
- The entry payload is JSON and its deserialiser ignores unknown members, so a
  padding field is skipped by builds that predate it.
- `revision` is **not** part of `EnvelopeContext`. It is a plain column, so
  changing what it contains breaks no authentication and no schema. The random
  value is drawn from `1..2^62` so that a build still doing `checked(revision + 1)`
  cannot overflow.

## Consequences

Someone holding the drive without the password still learns that a PocketVault
vault exists, roughly how large it is, and how many entries it holds. They no
longer learn which entries are edited often, how long any single entry is, when
backups were taken, whether a second factor is enrolled, or the auto-lock timeout.

`docs/threat-model.md` gains a row that states the readable header as a property of
the design rather than leaving it to be discovered.

The settings file disappearing is a one-way migration: it is imported into the
vault and deleted. A build that predates this decision falls back to defaults
rather than failing, which is the correct direction for a setting that only
governs locking.

## Rejected

**Encrypting the header under a key derived from the header.** Circular, and worth
recording because it looks plausible for about a minute.

**Keeping the settings file and encrypting it separately.** It would need its own
key, derived from a password the application does not have while locked. The
setting only matters after unlock, so the vault is where it belongs.

**Storing every entry in one large encrypted blob**, which would hide the count for
free. It would also mean rewriting the whole vault on every save — bad for a drive
with limited write endurance, worse for durability — and would foreclose the
per-record sync the future proposal depends on.

**Encrypting `entry_id`.** The identifiers are already opaque random GUIDs, and the
row count leaks regardless. It would add work and hide nothing.
