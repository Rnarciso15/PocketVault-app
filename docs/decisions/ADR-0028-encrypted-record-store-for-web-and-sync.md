# ADR-0028 — Encrypted record store separado para Web e sync

**Estado:** aceite; pressupostos de produto/cliente substituídos em parte pelos ADR-0036 e ADR-0037 · **Data:** 2026-09-20 · **Relacionadas:** ADR-0025, ADR-0026, ADR-0027, ADR-0036, ADR-0037

**Nota de âmbito:** as declarações abaixo de que a store não é source of truth e de que o Desktop é
offline-first pertencem ao contexto histórico desta decisão e foram ultrapassadas pelo ADR-0036.
O modelo técnico da encrypted record store, os envelopes opacos, os limites e as suas fronteiras
continuam aplicáveis; os papéis actuais dos clientes são os do ADR-0037.

## Contexto

O `vault.db` Desktop é local, portátil e offline-first. A réplica Web v2 é uma projeção sintética
read-only, não uma store, backup, upload protocol ou source of truth. Escrever por ASP.NET no
`vault.db` vivo criaria acoplamento Desktop/Web, conflitos SQLite, risco de corrupção e uma
dependência de disponibilidade incompatível com o Desktop.

## Decisão

O servidor terá uma **encrypted record store** separada. Ela é a autoridade operacional para os
records que o Web consegue escrever e servir; não abre, descobre, copia ou escreve `vault.db`, e
não transforma a development replica em store. A integração da store com o Desktop será uma fase
explícita de sync, não um efeito secundário da API Web.

O modelo lógico mínimo é:

```text
VaultState
  VaultId, StoreVersion

VaultRecord
  VaultId, RecordType, RecordId, Revision, State, Envelope?, AppliedStoreVersion

VaultChange
  VaultId, StoreVersion, RecordType, RecordId, Revision, State, Envelope?
```

`VaultRecord` tem chave primária `(VaultId, RecordType, RecordId)`. `VaultChange` tem chave
primária `(VaultId, StoreVersion)` e é append-only: contém o estado cifrado/tombstone produzido por
cada mutation aceite, para que um cliente possa pedir alterações desde um cursor. `State` é
`Active` ou `Deleted`; um record deleted não tem envelope. `RecordType` começa apenas em
`VaultEntry` e `VaultNote`. `DocumentMetadata` e chunks não são adicionados agora.

O store guarda apenas o envelope serializado já cifrado. Não guarda índice de título, categoria,
conteúdo, tags, password, timestamps do payload, chaves ou uma projeção plaintext. Em cada mutation
o servidor valida sintaticamente limites, ID canónico, tipo de envelope exposto e a correspondência
estrutural entre `VaultId`/`RecordId`/`RecordType` e o request; não afirma verificar AEAD nem
plaintext, porque não possui VEK.

### Metadata visível

| Metadata | Necessária | Visível ao servidor | Autenticada pelo ciphertext | Razão |
|---|---|---:|---:|---|
| AccountId | Sim | Sim | Não | identidade/autorização |
| VaultId | Sim | Sim | Sim no envelope ativo | scope e membership |
| RecordType | Sim | Sim | Sim no envelope ativo | separação de tipos e purpose |
| RecordId | Sim | Sim | Sim no envelope ativo | chave do record e binding |
| Revision | Sim | Sim | Não | CAS por record; opaca/aleatória |
| Envelope | Active | Sim | AEAD | conteúdo cifrado a entregar |
| StoreVersion | Sim | Sim | Não | cursor monotónico por vault |
| Tombstone state | Sim para delete | Sim | Não nesta primeira fundação | propagação operacional de delete |
| DeviceId | Não agora | Não | N/A | requer desenho de dispositivo futuro |
| IdempotencyKey | Sim em mutation | Sim | Não | retry sem duplicar write |
| Created/Updated server time | Não no record | Não | N/A | `StoreVersion` basta; logs/backup podem ter tempo operacional separado |
| Client timestamps | Não | Não | Dentro do envelope, se existirem | não são arbitragem de conflitos |

Não há contador de alterações por record, timestamp de payload em claro ou metadata de conveniência.

### Base de dados recomendada

o serviço separado, não para o cofre Desktop: transações condicionais, unicidade, concorrência,
backups e evolução de várias sessões/dispositivos são mais seguros e claros que SQLite num host
servidor. Não se adiciona a dependência agora; a sua licença, manutenção, operação Windows/Docker,
backup e publish terão de ser documentados antes da implementação.

## Backup e restore

A store requer backup próprio ciphertext-only de `VaultState`, records, changes, tombstones e
idempotência ainda retida. Um backup deve ser consistente numa única transação/snapshot. Restaurar
um backup antigo pode servir uma história válida mas antiga: `StoreVersion` ajuda clientes a
detetar regressão acidental normal, mas não cria proteção criptográfica contra rollback malicioso.
Restore operacional precisa de procedimento explícito, auditoria sem payload e rebootstrap de
clientes se o cursor deixar de ser seguro.

## Consequências

O Desktop continua utilizável offline e os seus backups continuam a cobrir o `vault.db` local; não
cobrem a store até existir sync e backup integrado. Esta decisão não cria tabela, endpoint, conta,
upload, sync ou mutation runtime.
