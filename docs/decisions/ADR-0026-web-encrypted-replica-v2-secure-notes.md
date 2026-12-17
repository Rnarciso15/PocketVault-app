# ADR-0026 — Réplica Web cifrada v2 para Secure Notes

**Estado:** aceite · **Data:** 2026-09-20 · **Relacionadas:** ADR-0017, ADR-0020, ADR-0025

## Contexto

A representação Web v1 contém um `VaultHeader` e envelopes de `VaultEntry`. É estrita e
deliberadamente não transporta notas. O Desktop já persiste Secure Notes como records próprios:
`notes(note_id, revision, envelope)`, cifrados com `EnvelopePurpose.VaultNote`.

O browser não pode combinar header, entries e notes de leituras separadas, pois uma réplica pode
ser substituída entre pedidos. A extensão não autoriza sync, escrita, upload, leitura de
`vault.db`, nem novos formatos criptográficos.

## Decisão

Há duas formas estritas da réplica cifrada:

```text
v1 { version: 1, header, entries }
v2 { version: 2, header, entries, notes }

entries: [ { entryId, envelope } ]
notes:   [ { noteId, envelope } ]
```

O Web novo aceita ambas. A v1 produz `notes: []` no modelo interno; a v2 exige a coleção
`notes`, mesmo vazia. Propriedades desconhecidas, duplicadas, ausentes ou não canónicas, versões
desconhecidas, IDs nulos, Base64URL com padding, coleções e envelopes acima dos limites falham
fechadas. O limite de um envelope de nota é 512 KiB + 128 bytes, o mesmo limite defensivo do
repositório SQLite Desktop; o snapshot inteiro continua limitado a 64 MiB.

O fluxo `/vault` usa somente `GET /api/vault/replica`, com `Cache-Control: no-store`, e recebe um
snapshot criado por uma só chamada ao leitor. Os endpoints v1 antigos continuam apenas para uma
réplica v1 e respondem erro público genérico perante v2; assim um Web antigo não apresenta
entries omitindo silenciosamente notas. Não existem rotas de escrita.

Os identificadores da v2 são Base64URL dos 16 bytes big-endian/RFC usados no PVHC/PVLT/AAD. A v1
continua a ler a codificação legada dos fixtures existentes; a fronteira HTTP sempre emite bytes
big-endian canónicos.

`BrowserVaultSession` mantém a única `CryptoKey` AES-GCM não extractable e acrescenta apenas a
operação tipada `decryptNote(noteId, envelope)`. Ela exige `VaultNote` (9), binding version 1,
`VaultKeyId`, `VaultId` e `NoteId` autenticados antes de aceitar plaintext. Não expõe VEK, key,
callback genérico ou decrypt arbitrário.

## Revision e payload

A revision é metadata do record SQLite Desktop e **não** atravessa esta réplica read-only:

```text
persistência Desktop: note_id, revision, envelope
payload cifrado:       id, title, content, category, createdUtc, updatedUtc, pad
projeção Web v2:       noteId, envelope
```

O browser não inventa, infere ou valida revision. Ela não é necessária para leitura e não deve ser
transformada prematuramente em protocolo de sync. `VaultNote` continua a usar o payload Desktop
existente, incluindo o padding; não há alteração a PVLT, PVHC, AAD, KDF, AES-GCM, `vault.db` ou
tabela `notes`.

## Consequências e riscos

O servidor vê somente o header necessário ao unlock, IDs opacos, envelopes, contagens e buckets de
tamanho. Nunca recebe password, MK, VEK, `CryptoKey`, título, categoria, Markdown ou outro
plaintext. A réplica não é backup, source of truth, upload nem sync.

O decrypt de uma nota iniciado antes de lock é sujeito à mesma generation/revogação da sessão; o
resultado não é publicado após lock. A limpeza de buffers owned é best-effort. Strings JavaScript,
memória Web Crypto, XSS, browser comprometido, substituição do código servido e replay/rollback de
um snapshot válido continuam riscos residuais. Freshness, revisions, tombstones, dispositivos e
conflitos pertencem ao futuro desenho de sync.
