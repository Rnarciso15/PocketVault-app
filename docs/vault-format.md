# Vault cryptographic format

> **`.pvbak-full` v2 implementado localmente (ADR-0093, 2026-11-15):** criação/restauro externos cifram/autenticam o manifesto com a VEK; o writer interno e os backups históricos continuam v1. Suite integral local passou (4.112 aprovados, 10 ignorados). Só foi testado em diretório temporário NTFS local. Revisão independente concluída; cópia pré-atualização e promoção em cada volume externo são gates antes de declarar suporte operacional. Tamanhos, estrutura SQLite e alguns IDs continuam visíveis. Ver [ADR-0093](decisions/ADR-0093-pvbak-full-v2-manifest-cifrado.md).

> **Kit de recuperação offline — ADR-0057, 2026-10-22:** encoding PVKR1, descriptor v1, wrapping AES-GCM da VEK, persistência schema 4, backup validado e fluxo Desktop offline implementados no worktree `ramo-interno`. Restore/build/test Release completos passaram (ClipboardGuard 12, Integration 362 + 4 skips opt-in, Unit 1266, Web Integration 254). Ensaio num dispositivo separado ainda pendente. Não altera PVLT v2 nem o binding dos payloads. Leitores Web/sync não suportam schema 4. A recuperação MFA existente não muda.

> **Proposta de recuperação, 2026-10-22 — não implementada:** [ADR-0057](decisions/ADR-0057-offline-vault-recovery-kit.md) e especificação propõem kit independente da master key e migração explícita. O formato efetivo não mudou nesta fase; a recuperação existente continua a exigir master key + recovery key. Não usar a proposta como contrato persistido antes da revisão e dos vetores.

Status: design baseline; implementation requires test vectors and an ADR confirming the selected Argon2id package.

Status: formato criptográfico em utilização; alterações exigem vetores e ADR próprios. A persistência local IndexedDB não muda PVHC/PVLT; ver ADR-0057.

## Key hierarchy

The master password is input only. Argon2id derives a 256-bit MK using a random 128-bit salt and versioned parameters. A random 256-bit VEK is wrapped with AES-256-GCM under the MK. Entry payloads are independently encrypted under the VEK. Changing the password rewraps the VEK.

Initial Argon2id policy target: 256 MiB, 3 iterations, calibrated parallelism, and an approximately 500–1000 ms target on the intended host. The application must enforce documented lower and upper bounds before allocating memory. A weaker compatibility profile must require explicit user action and warning.

## Browser-local persistence (ADR-0057)

`PocketVault.LocalVault` usa a versão técnica IndexedDB `1`, distinta do `header.schemaVersion` autenticado.
Guarda o header PVHC existente e envelopes cifrados de entradas/notas com IDs opacos e revisão aleatória.
Esta camada não altera chaves, AAD, KDF, envelope ou schema autenticado. A cópia pertence ao perfil do
browser e pode ser perdida por limpeza/eviction; não há backup nem proteção anti-rollback nesta fase.

## Envelope v2

A deterministic binary encoding will contain:

| Field | Rule |
|---|---|
| Magic | Fixed `PVLT` bytes |
| Envelope version | Unsigned integer, exactly v2 for the first persisted reader |
| Purpose | Wrapped key, entry, backup metadata, or future defined purpose |
| Algorithm | AES-256-GCM identifier |
| Key ID | Random opaque identifier, not key material |
| Nonce | Exactly 12 random bytes |
| Ciphertext length | Bounded unsigned length |
| Ciphertext | Encrypted payload |
| Tag | Exactly 16 bytes |

AAD includes magic, envelope version, purpose, algorithm, key ID, database schema version, record ID where applicable, Vault ID, and canonical context. Parsing validates sizes and allowed identifiers before cryptographic operations. Unknown versions and algorithms are rejected.

The first persisted implementation uses envelope **v2**. Its fixed authenticated header adds the Vault ID, so an entry envelope is bound to the vault, entry ID, schema version and `VaultEntry` purpose. A valid envelope cannot be transplanted to a different entry or vault.

The wrapped-VEK operation also receives a separately constructed canonical header context. It contains only format version, schema version, Vault ID, KDF algorithm, KDF parameters, salt and `WrappedVaultKey` purpose; it deliberately excludes the envelope ciphertext, nonce and tag. These values are validated and KDF bounds are enforced before any Argon2id derivation. Changing valid KDF metadata normally derives a different MK and fails AEAD authentication; the canonical AAD additionally makes the header-integrity relationship explicit and testable.

KDF metadata remains readable because it is needed before deriving the MK, but its canonical representation is included in the wrapped-key AAD. Manipulation therefore results in rejection after a bounded KDF attempt. Whole-database rollback cannot be prevented without trusted external state; authenticated generation counters can detect only some inconsistent rollback cases.

## Notes table

`notes` holds `(note_id, revision, envelope)`, the same shape as `entries`, created on demand
(when absent) with the EF-generated DDL described under
[SQLite DDL generation](#sqlite-ddl-generation-adr-0068), exactly as `vault_security` was. The envelope purpose is
`VaultNote`, distinct from `VaultEntry` and authenticated, so a note envelope cannot be read as
an entry or the reverse; the note id and Vault ID are in the same authenticated context, so a
note cannot be transplanted between records or vaults.

The plaintext is JSON — id, title, Markdown content, folder and timestamps — padded to a ladder
of 512 bytes doubling to 64 KiB, then to whole 64 KiB blocks. The ladder is finer than the
entry ladder because notes are usually short, and padding a 300-byte note to 4 KiB would cost
space without buying secrecy. Content is capped at 256 KiB; anything larger is a document, not
a note. See ADR-0017.

## Security metadata table

`vault_security` is an additive table holding one row: the Vault ID, a `generation`
counter and a single authenticated `metadata` blob. The blob carries the key envelopes
(`Password`, `Fido`, `Device`, `Recovery`), any enrolled FIDO factor records, the recovery
salt and a recovery-key check value. No secret is stored in the clear.

It does not change `vault_header`, `entries`, the envelope layout, the KDF or any AEAD
context, and the password unlock path never reads it. A vault created before the table
existed gains it on demand and keeps working unchanged.

`schema_version` stays at **1** and no `migrations` row is written. That field is
authenticated input to every envelope, not a migration counter: raising it would change the
associated data of the wrapped vault key and of every entry, and every existing vault would
fail authentication. See
[ADR-0010](decisions/ADR-0010-additive-vault-security-metadata.md), which also carries the
compatibility evidence.

### SQLite DDL generation (ADR-0068)

Since the Desktop SQLite persistence moved to EF Core, the `CREATE TABLE` statements are no
longer hand-written strings: `SqliteVaultSchemaCreator` asks EF's `IMigrationsModelDiffer` for
the operations that create the mapped model and `IMigrationsSqlGenerator` for the SQL, and runs
it through the open connection and transaction. Both are EF internal services with no
cross-version guarantee, so every EF upgrade must re-run the schema tests below.

The on-disk **format is unchanged**: same tables, columns, types, nullability, primary and unique
keys and CHECK expressions as the earlier ADO.NET code. Differences a reader of `sqlite_master`
may see:

- Constraints are now **named** (`PK_<table>`, `AK_sync_outbox_idempotency_key`, `CK_<table>_<rule>`)
  (CHECKs and the unique key as table constraints); the earlier DDL used anonymous inline ones. SQLite reports the
  name in `CHECK constraint failed: <name>`. Constraint names are not part of the format and no
  code reads them.
- The integer primary keys (`singleton`, `migrations.schema_version`) are generated **without
  `AUTOINCREMENT`** (`ValueGeneratedNever`), so no `sqlite_sequence` table exists, as before.
  They remain nullable `INTEGER PRIMARY KEY` rowid aliases, as before.
- The text of `sql` in `sqlite_master` therefore differs from the earlier vaults. Vaults created by
  either version open and are written by the other; this is covered by
  `SqliteLegacySchemaCompatibilityTests` (structure, CHECKs, no `AUTOINCREMENT`, compared with the
  exact earlier DDL in `LegacySqliteVaultDdl`) and `SqliteLegacyVaultFixtureTests` (a vault created
  by commit `4cd6d365` is opened, read and written by the current code without touching its DDL).
  The inverse (a vault created by the current code, read and written by the earlier repository)
  was verified by hand once with a throwaway tool on the `4cd6d365` code.

Remaining hand-written SQL in `Infrastructure/Persistence`: pragmas on open (`journal_mode`,
`synchronous`, `foreign_keys`), `sqlite_master`/`pragma_table_info` shape and existence checks,
the `typeof`/`length` blob-bound validations that run before any blob is materialised, the
`INSERT OR IGNORE INTO migrations`/`sync_cursor` and `UPDATE vault_header` statements of the
documents, sync and recovery-kit migrations, a few `SELECT` of the header/kit rows used by those
migrations, and the DDL execution itself (EF-generated text run through `SqliteCommand`).

### Local sync migration 3

The local sync foundation uses the existing `migrations` table with `schema_version = 3` as a
database-migration identifier. It does **not** change `vault_header.schema_version`, the
authenticated value above, and does not rewrite any envelope. After a validated encrypted
pre-migration backup, the migration creates `sync_outbox`, `sync_cursor`, and
`sync_tombstones`, with bounded ciphertext-only envelopes and opaque identifiers. The exact
shape is checked after the table is created (when absent) with the EF-generated DDL; a table from
another schema is rejected.
See [ADR-0039](decisions/ADR-0039-migracao-local-de-sync-e-outbox.md).

The encrypted `PrivateEnvelope` may also contain `DesktopSyncCredential`, an opaque bounded ASCII
bearer plus its `ClientId` and UTC expiry. It is additive JSON inside the existing VEK-protected
envelope; it is never written to the clear security metadata block. The Desktop reads a temporary
copy only while unlocked and must zero it after the HTTP request.

### Kit de recuperação offline — schema do cofre 4

O schema estrutural **4** identifica um cofre Desktop com kit confirmado. A migração explícita transforma schema 1 ou 2 em 4, cria a tabela `vault_recovery_kit` e, quando necessário, a estrutura `documents`; schema 3 do cabeçalho é reservado e recusado (a migração local de sync 3 acima é um identificador distinto). Uma linha do kit contém Vault ID, Recovery ID, geração positiva e o descriptor PVKR cifrado de 191 bytes. Não contém a chave Base32.

O descriptor PVKR v1 é `PVKR` + versão (1) + geração UInt64 big-endian + Vault ID, Vault Key ID e Recovery ID em GUID big-endian + comprimento (126) + envelope PVLT. Os primeiros 61 bytes são AAD adicional. A chave aleatória de 256 bits cifra a VEK pelo propósito reservado 13, usando `ICryptoService`/AES-256-GCM existente. O segredo em Base32 é transitório e nunca é persistido.

A ativação valida uma cópia `.pvbak` com o restauro profundo antes de abrir a transação; o commit compara header, descriptor e bytes da metadata de segurança, e atualiza schema, header e kit atomicamente. Apenas cofres sem tabelas locais de sync são aceites. O binding dos payloads não muda: entradas, notas e documentos permanecem byte a byte iguais; só a VEK é reembrulhada sob o AAD do cabeçalho schema 4. Um backup anterior ao kit não pode substituir um cofre ativo schema 4. A ligação posterior de sync permanece bloqueada até um contrato Web próprio.

The recovery envelope key derives from the master key **and** the recovery key together, so
a recovery key substitutes for a lost second factor and cannot recover a forgotten master
password.

### TOTP enrolment

The security metadata gained two additive, nullable fields: a `Totp` key envelope and the
code's shape — algorithm, digits, period. The shape is not a secret and sits in the cleartext
JSON beside the rest. The secret does not: it is an authenticated envelope with its own
`TotpSecret` purpose, encrypted under the vault key, so it is readable exactly when the vault
is already readable and never before.

That is the whole of the guarantee, and
[ADR-0011](decisions/ADR-0011-totp-as-an-application-control.md) is explicit that it is not
protection against someone who takes the drive. A vault written before these fields reads
them as absent; a reader that predates them ignores them. `schema_version` does not move, for
the reason ADR-0010 gives.

### Private metadata, opaque revisions and padding

Three additive changes from
[ADR-0014](decisions/ADR-0014-encrypt-what-can-be-encrypted.md), none of which moves
`schema_version` or `format_version`:

**A `Private` envelope** in the security metadata, with its own `PrivateMetadata` purpose,
encrypted under the vault key. It carries what is only read after unlock: the TOTP shape, FIDO
factor display names, and the auto-lock settings. The cleartext block keeps only what recovery
needs before a VEK exists — the recovery salt, which is not a secret, and the generation. A
vault written before this reads the envelope as absent and falls back to the old cleartext
fields; the next write moves them and clears the originals.

**`entries.revision` is random, not sequential.** It is drawn from `1..2^62` on every write.
Optimistic concurrency compares exact values and never orders them, so nothing depends on the
sequence, and the column type does not change. The range is bounded so that a build still
performing `checked(revision + 1)` cannot overflow.

**Entry payloads are padded** to 256, 512, 1024, 2048 or 4096 bytes, and to multiples of 4096
above that, before encryption. The padding is a `pad` property inside the JSON payload, which
deserialisers ignore as an unknown member, so builds that predate it are unaffected.


## Criação do primeiro cabeçalho Web

O browser pode criar o primeiro `VaultHeader` em formato 2/schema 1 usando o formato e os parâmetros Argon2id já existentes (256 MiB, 3 iterações, paralelismo 4). A VEK aleatória é embrulhada no envelope já definido com AES-256-GCM e o contexto autenticado do cabeçalho. O servidor recebe apenas este cabeçalho cifrado. A operação de inicialização é de uma só gravação e recusa substituir um cabeçalho ou inicializar por cima de registos, documentos, estado ou snapshots existentes. Não foi introduzido formato nem primitiva criptográfica nova.

## Envolvente de partilha entre contas — formato 2 (ADR-0100)

Não faz parte do cofre: é um objeto autónomo guardado em `account_shares`. HPKE RFC 9180 modo base, DHKEM(P-256, HKDF-SHA256) + HKDF-SHA256 + AES-256-GCM, com chave de item aleatória por partilha. AAD = formato ‖ shareId ‖ dono ‖ destinatário ‖ tipo ‖ versão do item (int32 LE) ‖ versão de chave do dono (int32 LE) ‖ versão de chave do destinatário (int32 LE) ‖ expiração (int64 LE, segundos Unix, 0 = sem expiração). Assinatura ECDSA P-256 (P1363) sobre `pocketvault-share-envelope-sig-v2` ‖ AAD ‖ partes com prefixo de comprimento. O formato 1 não é aceite. Vetores JS↔C# em `tests/client/fixtures/sharing-interop-v1.json`.
