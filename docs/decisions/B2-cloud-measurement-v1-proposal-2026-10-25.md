# PocketVault — proposta de medição Cloud MeasurementVersion 1

**Data:** 2026-10-25
**Estado:** proposta para aprovação; nenhuma alteração funcional ou de schema.
**Âmbito:** medição lógica por AccountId na B2 individual Pro. Família e quota agregada permanecem na Fase E.

## 1. Estados das decisões

### Confirmado pelo proprietário

- Pro Cloud individual: **5 000 000 000 bytes decimais** por conta.
- Free e Lifetime Local não incluem capacidade Cloud.
- B2: área de conta, direitos server-side e quota individual; quota Família fora da B2.
- Sem eliminação automática no downgrade. A janela provisória de 30 dias de leitura/exportação Web e a retenção continuam pendentes para decisão na Fase D.
- Entitlement, identidade e Owner continuam fail-closed conforme B1. Desktop local permanece utilizável offline.

### Proposta técnica ainda não aprovada

Este documento propõe uma função determinística `MeasureV1` sobre registros lógicos SQL/filesystem, reserva por AccountId e reconciliação. O algoritmo não foi implementado nem validado por fixtures. A contabilização de revisões históricas é uma escolha técnica com impacto comercial; requer aprovação explícita.

### Pendente

- Regra de revisão histórica e retenção após escrita/remoção, inclusive quando `vault_changes` continua a guardar versões antigas.
- Associação de quota para vaults com mais de uma membership Owner, se esses casos forem suportados. B2 individual precisa de um pagador único ou de uma regra aprovada; não inferir prioridade a partir da ordem das rows.
- Incluir ou excluir a quota lógica de `vault_headers`. A proposta abaixo inclui o header persistido por vault; produto deve confirmar.
- Tratamento/retenção dos snapshots copiados e limpeza dos seus registros órfãos.
- Prazo de lease, vida máxima, cap simultâneo, retenção idempotente e política de GC.

## 2. Inventário read-only dos objetos Cloud

As referências de linha são para o código local observado nesta worktree, que permanece com alterações não commitadas. Estado existente é separado da regra proposta.

| Objeto e identidade lógica | Fonte/persistência observada | Campos e representação | Criação/remoção e limites observados | Duplicação e dependência offline |
|---|---|---|---|---|
| Header do vault — `(vault_id)` | `vault_headers`, `SqlServerVaultHeaderStore` | `format_version`, `schema_version`, algoritmo/parâmetros KDF, `salt` binário de 16 bytes, `vault_key_id`, `wrapped_vault_key` binário até 1024 bytes; timestamps são operacionais. Valores binários preservados byte a byte. | Criado por inicialização/import; substituir header existente não é permitido. | Proposta: contar uma vez o header do vault Owned; não contar cópias/exportações externas. Confirmar se faz parte da quota comercial. |
| Versão de registro cifrado — `(vault_id, record_type, record_id, revision)` | Evento em `vault_changes`; projeção corrente em `encrypted_vault_records`. `CreateAsync`, `UpdateAsync`, `DeleteAsync` alteram projeção e acrescentam evento na mesma transação SQL (`SqlServerEncryptedVaultRecordStore.cs:71-180`). | `VaultEntry`, `VaultNote` ou `VaultDocument`; envelope `varbinary(max)` opaco; tipo, GUID, revisão, `store_version`, flag de eliminação. Sem serialização/re-criptação pelo servidor. `AuthModels.cs:17,24`. | Create/update acrescentam revisões. Delete grava envelope nulo e tombstone. Limites de envelope: Entry 1 048 704 B; Note 524 416 B; metadata de documento 65 664 B (`AuthPorts.cs:36-54`). Não foi localizado purge de `vault_changes`. | A projeção atual duplica a versão mais recente do change log. Snapshot também copia a projeção. Cada payload deve ser cobrado uma vez por versão lógica, não uma vez por cópia SQL. Clientes offline dependem de deltas/cursors e tombstones. |
| Estado do sync — `(vault_id)` | `vault_state` | `store_version` monotónico, `bigint`. | Atualizado na mesma transação que cada alteração de registro. | É cursor de infraestrutura, não conteúdo do utilizador; proposta exclui a row, mas inclui os 8 bytes de `store_version` em cada evento de versão contabilizado. |
| Evento/tombstone — `(vault_id, store_version)` | `vault_changes` | `store_version`, `record_type`, `record_id`, `revision`, `is_deleted`, envelope opcional. Cada create/update/tombstone contém um evento histórico. | Eventos lidos após cursor; não foi encontrada remoção. | Proposta inclui todos os eventos retidos: eventos ativos incluem envelope; tombstone inclui metadata fixa. Retenção é pendente e pode elevar consumo com edições sucessivas. |
| Snapshot de sync — `(snapshot_id, vault_id, store_version)` e `(snapshot_id, type, record_id)` | `vault_sync_snapshots` e `vault_sync_snapshot_records` | Snapshot regista versão e expiração; tabela filha copia IDs, revisão e envelope da projeção atual. Snapshot criado por transação `RepeatableRead`; expiração atual é solicitada pelo endpoint para cinco minutos. | `CreateSnapshotAsync` apaga parents expirados e copia records vivos. O schema mostrado não declara FK/cascade para a tabela filha e o código observado não apaga explicitamente filhos ao eliminar o parent (`SqlServerAuthSchemaMigrator.cs:83-88`, `SqlServerEncryptedVaultRecordStore.cs:214-260`). | Proposta exclui cópias do cálculo lógico para não cobrar a mesma revisão outra vez. **Risco físico:** filhos órfãos podem persistir; confirmar em SQL descartável e fechar limpeza operacional antes de considerar o armazenamento sustentável. |
| Metadata documental cifrada — mesma chave de versão de `VaultDocument` | `encrypted_vault_records` e `vault_changes` | Envelope opaco até 65 664 B contém a metadata/document identity cifrada do cliente; bytes exatos da coluna. | Segue create/update/delete de registros e respetivas revisões. | Cobrar como versão `VaultDocument`; não decifrar/parsing no servidor. Não somar novamente campos cifrados presentes na metadata. |
| Header de conteúdo documental — `(vault_id, content_id)` | `document_contents.header` | Blob de header até 1024 B; SQL também guarda estado, chunk count, bytes plaintext declarados, ciphertext agregado e timestamps. | Begin cria row `Uploading`; Commit guarda header e total medido e passa para `Committed`; Abort é estado terminal. | Proposta cobra header e campos estáveis de identidade/dimensões; exclui status/timestamps e campo agregado redundante. Metadata cifrada do documento em `VaultDocument` é outro objeto lógico. |
| Chunk cifrado — `(vault_id, content_id, chunk_index)` | Ficheiros `.pvchunk` em `DiskDocumentContentStore` | Bytes opacos; nome indexado. Escrita temp + flush + rename; mesmo índice/bytes é replay; bytes diferentes conflitam. Ciphertext é plain bytes + 94 bytes por chunk. | Até 250 chunks, documento claro máx. 262 144 000 B; chunk máx. 1 048 670 B; plaintext/ciphertext total é verificado no Commit (`DocumentContentStore.cs:9-29`, `DiskDocumentContentStore.cs:45-120`). | Fonte única de payload chunk no filesystem. `ciphertext_bytes` em SQL é total derivado e não se soma novamente. Uploads abortados/temporários não são conteúdo comprometido; limpeza pendente é métrica física distinta. |
| Reserva/ledger proposto | Não existe no runtime atual | Planeado em SQL por AccountId, operação e objeto; não é dado de cofre nem quota consumida até conversão. | Não implementado. | Excluir bytes das próprias rows, índices e log transacional do cálculo de quota. Medir seu custo físico em operação. |
| Chave de idempotência | `write_idempotency` | Hash de request, status/body pequeno e timestamp; body máximo 4096 B, sem ciphertext (`SqlServerIdempotencyStore.cs`). | Begin/Complete/Abandon em transações separadas; purge API existe, sem chamada de lifecycle localizada na inspeção anterior. | Excluir do consumo lógico do cofre; monitorar crescimento e corrigir lifecycle separadamente. |
| Auth, membership, rate-limit e metadados operacionais | `accounts`, `vault_memberships`, sessões e restantes tabelas de controlo | Identidade, role, timestamps, limites e flags de estado. | Criados/alterados pelos fluxos de conta e controlo. | Excluir de quota de conteúdo. Membership/Owner é usado para derivar quais vaults entram no agregado, nunca como bytes de conteúdo. |

## 3. MeasurementVersion 1 — fórmula proposta

`MeasureV1` é uma regra aritmética sobre campos persistidos, não um novo encoding de envelope ou formato criptográfico. Para os campos binários, usar o comprimento exato dos bytes armazenados (`DATALENGTH`/`byte[].Length`/bytes do ficheiro). Para metadata de controlo incluída, usar largura lógica fixa dos tipos SQL Server (`uniqueidentifier=16`, `smallint=2`, `int=4`, `bigint=8`, `bit=1`). Não somar overhead de páginas SQL, índices, filesystem, logs, backup ou réplicas físicas.

Todos os acumuladores e deltas usam `bigint`/`long` em contexto `checked`; resultado negativo, overflow, tipo desconhecido, envelope inválido ou divergência entre projeção/change log faz a medição falhar fechada e sinaliza reconciliação. Nunca saturar, truncar, arredondar ou converter para floating point.

### 3.1 Envelope por versão de registro

Para cada versão lógica distinta identificada por `(vault_id, record_type, record_id, revision)`:

```text
RecordVersionBytes = 8 (store_version) + 2 (record_type)
                  + 16 (record_id) + 8 (revision) + 1 (is_deleted)
                  + envelope_bytes
```

`envelope_bytes = DATALENGTH(envelope)` quando vivo; `0` quando tombstone. Assim metadata fixa = 35 bytes por evento. O `vault_id` é chave de partição/associação Owner e não se repete no custo por item. `updated_utc` não entra porque não é conteúdo/sync payload. `store_version` entra porque clientes o consomem como cursor. Envelopes incluem os bytes de header/nonce/tag já serializados; não somar overhead criptográfico de novo.

Para `encrypted_vault_records` e `vault_changes`, a chave lógica deduplica a projeção com o evento da mesma revisão. Se ambas as fontes têm a chave, campos `is_deleted` e bytes do envelope têm de coincidir exatamente, senão reconciliador reporta inconsistência e não ajusta consumo. Eventos históricos distintos por revisão contam separadamente. Para registro legado sem evento equivalente, contar a row atual como uma versão com seus campos e um `store_version` de fallback definido pelo reconciliador; até definir esse fallback no schema, **a conta legada fica em estado de reconciliação pendente e não pode receber quota/escrita com saldo presumido**. Não inventar revisão/evento.

### 3.2 Header do vault

Proposta de incluir cada `vault_headers` único associado a vault Owned, excluindo `created_utc`:

```text
VaultHeaderBytes = 16 (vault_id) + 2 (format_version) + 8 (schema_version)
                 + 2 (kdf_algorithm) + 4 (kdf_memory_kib)
                 + 4 (kdf_iterations) + 4 (kdf_parallelism)
                 + 16 (vault_key_id) + DATALENGTH(salt)
                 + DATALENGTH(wrapped_vault_key)
```

Salt atualmente tem 16 bytes; `wrapped_vault_key` tem 1–1024 bytes. Exemplo sintético com 64 bytes wrapped: 56 + 16 + 64 = **136 bytes**. Produto ainda deve confirmar se o header pertence à quota Pro.

### 3.3 Conteúdo documental

Por conteúdo committed ainda retido:

```text
DocumentContentBytes = 16 (content_id) + 4 (total_chunks)
                     + 8 (total_plaintext_bytes) + DATALENGTH(header)
                     + Σ (4 (chunk_index) + actual_chunk_file_bytes)
```

`ciphertext_bytes` SQL é validação/agregado da soma dos chunks e não é contado outra vez. `state`, created/committed timestamps, `cleanup_attempted_utc`, diretórios/nomes, `.tmp` e filesystem overhead são operacionais e excluídos da quota lógica. O conteúdo comprometido só deixa de contar após eliminação física durável segundo a retenção/GC que vier a ser aprovada. Upload parcial tem reserva, não consumo final; após Begin válido, o teto cifrado máximo reservado deve ser calculado de forma checked dos tamanhos autorizados e ajustado por bytes aceites.

Para plaintext 1 048 577 bytes, 2 chunks, header sintético de 32 bytes e ciphertext chunks de 1 048 670 + 95 bytes:

```text
16 + 4 + 8 + 32 + (4 + 1 048 670) + (4 + 95) = 1 048 833 bytes
```

Para um documento máximo de 262 144 000 plaintext bytes, 250 chunks, overhead cifrado de 94 bytes/chunk e header máximo 1024 bytes: payload cifrado 262 167 500; metadados da fórmula 16+4+8+1024+1000; total = **262 169 552 bytes**. O envelope `VaultDocument` metadata é uma versão separada e adiciona seus bytes de envelope +35 segundo a fórmula de record.

### 3.4 Tombstones, snapshots e versões

- Uma tombstone em `vault_changes` custa **35 bytes** pela fórmula de evento (envelope nulo); a projeção apagada equivalente deduplica pela mesma identidade/revisão.
- Snapshot e `vault_sync_snapshot_records` duplicam envelopes de versões já contabilizadas: excluídos da quota lógica para evitar cobrança dupla. Retenção física de snapshot rows deve ser medida separadamente e a possível fuga de rows filhas expiradas deve ser provada/fechada em fixture.
- Versões anteriores guardadas no change log continuam contabilizadas enquanto persistirem/forem necessárias a sync. Não há purge de `vault_changes` observado. Essa regra pode tornar revisões frequentes relevantes à quota e **requer decisão de produto/retention** antes da implementação.
- Se política futura remover change events após compaction, cada versão lógica ainda retida precisa de uma fonte canónica não duplicada e algoritmo/reconciliação versionados. Não reduzir consumo por snapshot/replica/retention presumida.

### 3.5 Delta, substituição e legado

Uma operação cria uma reserva do crescimento/bytes máximos; converte para consumo com a transação que confirma a nova versão/evento. Update adiciona nova versão histórica conforme regra acima. Não subtrair versão antiga por simples substituição. Delete adiciona tombstone; versão antiga retida segue contada. Delta é `newLogicalTotal - oldLogicalTotal` em checked arithmetic; reserva necessária é `max(0, delta)` para escrita conhecida, ou teto para upload. Decréscimo só por remoção elegível e confirmada de bytes da fonte canónica.

Na migração inicial, executar inventário/reconciliação em SQL/filesystem descartável e depois em procedimento aprovado para dados existentes. Só publicar `MeasurementVersion=1` para conta quando todas as fontes legacy convergirem; discrepancies ficam bloqueadas para investigação, nunca são resolvidas assumindo zero ou concedendo capacidade extra.

## 4. Regras de ownership e agregação

Consumo agregado é a soma dos objetos dos vaults de propriedade da conta, AccountId vindo da sessão e membership Owner consultada no servidor. `vault_id` do cliente nunca determina quota nem identidade. Antes da B2, definir a regra para vault com zero ou múltiplos Owner. A proposta simples é exigir exatamente um billing owner por vault individual; se encontrar zero/múltiplos, falhar fechado para novas escritas e requerer resolução explícita. Não usar a quota individual para decidir memberships/família.

## 5. Regras de reconciliação

1. Leitura consistente de SQL por AccountId/vault e lista de conteúdos committed, com filesystem contido no root configurado.
2. Agrupar records e change events por chave lógica/revisão; conferir duplicatas byte a byte, incluir versões históricas e tombstones apenas uma vez.
3. Comparar `ciphertext_bytes` com soma real de chunks e expected plaintext+94×chunks; contar os bytes reais dos arquivos válidos.
4. Enumerar headers, snapshots, temporários e diretórios órfãos separadamente. Snapshot/temporários não alteram o total lógico, mas entram no relatório de storage hygiene.
5. Produzir dry-run com AccountId/vault IDs autorizados, contagens e bytes; nunca material, payload, envelope ou conteúdo em logs. Reparo é explícito, auditável, idempotente e separado da leitura.
6. Comparação com ledger/reservas e `MeasurementVersion`. Drift, overflow, fonte inacessível ou ownership ambíguo => resultado `Unknown/NeedsReconciliation`; não permitir novas escritas com capacidade presumida.
7. Só atualizar ledger quando fonte e ownership forem consistentes; contabilização e mutação devem ser transacionais para evitar race do reconcile contra escrita. Não apagar versões/tombstones como “correção”.

## 6. Aprovação necessária

Para fechar MeasurementVersion 1, o proprietário precisa decidir: (a) incluir `vault_headers`; (b) cobrar versões históricas de `vault_changes` e com que política de retenção; (c) tratamento de legacy rows sem change event; (d) regra de billing owner único; (e) exclusão lógica de snapshots com uma política garantida de limpeza de rows filhas; e (f) algoritmo/formato de ledger e momento de conversão da reserva. Até aprovação, isto é proposta auditável, não quota implementável.

## Referências de código observadas

- `src/PocketVault.Web.Application/Auth/AuthModels.cs:17-27`
- `src/PocketVault.Web.Application/Auth/AuthPorts.cs:36-72`
- `src/PocketVault.Web.Application/Vault/DocumentContentStore.cs:9-29`
- `src/PocketVault.Web.Infrastructure/SqlServer/SqlServerAuthSchemaMigrator.cs:49-88,148-151`
- `src/PocketVault.Web.Infrastructure/SqlServer/SqlServerEncryptedVaultRecordStore.cs:71-180,193-260`
- `src/PocketVault.Web.Infrastructure/SqlServer/SqlServerVaultHeaderStore.cs:15-88`
- `src/PocketVault.Web.Infrastructure/SqlServer/SqlServerDocumentContentsStore.cs:18-110`
- `src/PocketVault.Web.Infrastructure/Vault/DiskDocumentContentStore.cs:45-145`
- `src/PocketVault.Web.Infrastructure/Vault/DocumentContentCleanupService.cs:8-53`
- `src/PocketVault.Web/Auth/EncryptedVaultRecordEndpoints.cs:136-171`

Sem alterações a estes ficheiros. Esta especificação não altera formatos criptográficos, não implementa B2 e não autoriza migração ou operação real.
