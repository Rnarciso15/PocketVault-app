# ADR-0005: Persist envelope v2 with authenticated vault-header context

Status: Accepted

The first persisted PocketVault format is envelope v2.  It includes the Vault ID
in the binary envelope header and in AEAD associated data.  Entry encryption is
therefore bound to the Vault ID, Entry ID, schema version and `VaultEntry`
purpose.  A valid blob cannot be moved to another entry or vault.

The wrapped VEK has a second, deterministic associated-data context.  It
contains only the format and schema versions, Vault ID, KDF algorithm and
parameters, salt, and `WrappedVaultKey` purpose.  The envelope nonce,
ciphertext, and tag are intentionally not part of this context.  Every header
field, including strict Argon2id bounds, is validated before key derivation.

This supersedes the unpersisted envelope-v1 design wording.  There was no
released or committed v1 vault format, so no user-data migration is required.
Future changes to the persisted envelope or header require a versioned
migration, validated encrypted pre-migration backup, compatibility tests, and
an ADR.

The external `entries.revision` is only optimistic-concurrency metadata.  It
does not detect coherent database rollback; that needs trusted external state
and is explicitly out of scope for this format.

## Gate de migração Documents — correção implementada (2026-10-16)

A ativação de esquema cria e preserva um `.pvbak` por `IBackupService`, valida-o profundamente pelo percurso `VaultRestoreService.PrepareAsync` com a password e `VaultAccess` vivos, exige plano completo e `VaultId` idêntico, e descarta a preparação antes da transação de migração. Nunca chama `CompleteAsync` durante a validação. Falhas de backup/validação abortam antes de mudar o cabeçalho/esquema. Evidência e limites em `docs/current-status.md` e `docs/final-audit-2026-10-14.md`; não houve vault real nem migração de produção.
