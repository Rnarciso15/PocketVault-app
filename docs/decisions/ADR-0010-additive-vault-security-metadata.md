# ADR-0010: Keep vault_security additive and leave the schema version alone

Status: Accepted

## Context

A second-factor foundation was committed without this record: a `vault_security`
table, the `VaultKeyEnvelopeKind` set (`Password`, `Fido`, `Device`, `Recovery`),
`FidoFactorRecord`, a recovery envelope, and a `Yubico.YubiKey` FIDO2 provider.
None of it is reachable from the unlock path and no view enrols a factor. Only
vault creation touches it, to produce a recovery key.

`AGENTS.md` requires an ADR, a versioned migration, a validated encrypted
pre-migration backup, compatibility tests and a `vault-format.md` update for any
storage-format change. The table shipped with none of them. This ADR is that
record, written after the fact and saying so.

## The migration that must not happen

The obvious remedy — increment `schema_version` and write a `migrations` row — is
wrong here, and stating why is the main purpose of this decision.

`schema_version` is not a database migration counter. It is authenticated input.
`CryptoEnvelopeCodec` writes it into the binary envelope header covered by AEAD
associated data, and `VaultHeaderContextCodec` places it in the canonical
wrapped-VEK context. `VaultHeaderContextCodec.ValidateHeaderFields` rejects any
value other than 1 before key derivation runs.

Incrementing it would therefore change the associated data of the wrapped vault
key and of every entry envelope. Every existing vault would fail authentication
on the next open. A vault-wide re-encryption, and the pre-migration backup that
would have to protect it, is a large and risky operation. Nothing about adding an
empty table justifies it.

## Decision

1. `vault_security` is an **additive** table. It holds `vault_id`, a `generation`
   counter and one authenticated `metadata` blob. It does not alter
   `vault_header`, `entries`, the envelope format, the KDF or the AEAD contexts.
2. `schema_version` stays at 1, and no row is written to `migrations`. The
   `migrations` table remains created and unused; it is reserved for a change
   that alters what already exists, which this is not.
3. `EnsureSecuritySchemaAsync` creates the table on demand for a vault that
   predates it. This is the whole of the upgrade path, and it is idempotent.
4. A vault whose `vault_security` row is absent behaves exactly as before. The
   password unlock path never consults it.
5. The recovery envelope key derives from the master key **and** the recovery key
   together. A recovery key therefore replaces a lost second factor and does not
   recover a forgotten master password. Any interface that shows it must say so.
6. Reaching a factor that participates in unlocking — wiring the FIDO2 provider,
   or a TOTP field — is a separate decision and needs its own ADR. This one
   authorises no change to authentication.

## Compatibility evidence

`tests/PocketVault.IntegrationTests/VaultSecurityCompatibilityTests.cs` executes the
claim rather than asserting it in prose. It drops the table from a real vault to
reproduce one created before it existed, and then shows:

- the vault opens, reads its existing entry and accepts a new write;
- `schema_version` is still 1 and `migrations` is still empty;
- a vault that does carry security metadata opens with the password alone;
- the recovery envelope unwraps the same vault key the password does, and a wrong
  recovery key is refused even when the master key is correct.

No pre-migration backup is prescribed, because nothing existing is rewritten. The
pre-import backup already required by ADR-0008 is unaffected.

## Consequences

The tree matches its own rules again, and the reasoning that rules out a schema
bump is written down where the next person will look for it.

**Resolved by ADR-0015 on 2026-09-08: the dependency was removed.** The paragraph below is
kept as written, because it is the reasoning that led there.

`Yubico.YubiKey` is now recorded in `dependencies.md`. It carries native assets
(`Yubico.NativeShims.dll`) that travel in the portable publication, which is a real
cost for a capability nothing currently reaches. Removing it is a live option if
FIDO2 is not wired within a reasonable time; that would also be an ADR.

The dead code remains dead on purpose. Deleting it would discard a considered
design, and enabling it would change authentication without a decision. It stays,
recorded, until the second-factor decision is taken.

## Rejected

**Incrementing `schema_version`.** It is AEAD input, not a migration counter. See
above.

**Writing a `migrations` row anyway, for tidiness.** It would record a migration
that did not happen and invite a future reader to trust that table as a history it
does not keep.

**Deleting the table and the MFA code to restore the invariant.** Vaults created
since the change already carry a row. Removing the reader without removing the
data is how a format acquires an unreadable corner.
