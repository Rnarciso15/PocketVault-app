# Proposta — retenção e quota de `vault_changes` (achado R4-A1)

**Estado (2026-12-16):** proposta A + B **aprovada pelo proprietário e implementada no código**; migração `20261216000100_VaultChangesRetention` escrita mas **não aplicada a nenhuma base real**, e **backfill não executado** (exige backup/restauro verificado). Quota: o feed não conta (opção i, recomendada). Janela de tombstones: 90 dias (`PocketVault:Vault:TombstoneRetentionDays`, mínimo 7). Implementação: compactação em `AppendChangeAsync`, `PurgeExpiredTombstonesAsync` + `VaultChangeRetentionService` (horária), `410 resync-required` (`since > 0` abaixo de `vault_state.min_cursor`), cliente Sync lança `SyncResynchronizationRequiredException`. Testes: 3 novos/ajustados na loja SQL, ensaios de migração e oráculo de esquema atualizados, 1 teste do leitor Sync. **Por verificar:** o tratamento da ressincronização no Desktop e na extensão de ponta a ponta; carga de escrita (deadlocks). Texto original da proposta:

(histórico) Pelas regras do projeto, a implementação exige ADR aceite, migração aditiva, backup/restauro verificado e testes de compatibilidade. Pelas regras do projeto, a implementação exige ADR aceite, migração aditiva, backup/restauro verificado e testes de compatibilidade. Origem: `docs/performance/revisao-codigo/R4-base-de-dados-2026-12-16.md` (A1, severidade alta).

## Problema (verificado no código)
`AppendChangeAsync` grava em `vault_changes` o **envelope completo** de cada `Create`/`Update` e um tombstone no `Delete`; nada apaga estas linhas (só a eliminação de conta). A quota lógica soma só os registos vivos. Consequências: (1) crescimento ilimitado da base por escrita autenticada, fora da quota, travado apenas pelo limite de pedidos; (2) «apagar» um registo deixa no servidor todas as versões cifradas anteriores; (3) a tabela não tem chave primária (o EF inventa `(VaultId, StoreVersion, RecordId)`).

## O que os clientes precisam (para o desenho ser seguro)
O Desktop e a extensão leem `GET /api/vaults/{id}/changes?since=N` e avançam o cursor pela última `store_version`. Um cliente só precisa, para cada registo alterado depois do seu cursor, da **versão mais recente** desse registo (ou do tombstone). Versões intermédias não são necessárias. Já existe o conceito de «ressincronização total» (`SyncResynchronizationRequiredException`, snapshots em `sync-snapshots`) para quando o histórico não chega.

## Opções
**A — Compactação em linha (recomendada).** Na mesma transação de cada `Create/Update/Delete`, apagar as linhas anteriores da mesma chave `(vault_id, record_type, record_id)` com `store_version` menor. Invariante: **no máximo uma linha por registo**. Lossless para qualquer cursor: quem está antes recebe a versão final; quem está depois já a tem. Elimina as cópias antigas de registos apagados. Custo: um índice aditivo `(vault_id, record_type, record_id, store_version)` e um `DELETE` indexado por escrita.
**B — Tombstones com janela.** Os tombstones (sem envelope) ficam N dias (proposta: 90) para os clientes offline saberem das eliminações; depois são apagados e `vault_state.min_cursor` (coluna aditiva anulável) avança. `changes?since < min_cursor` devolve `410 resync-required`, e os clientes recorrem ao snapshot. Evita tombstones eternos.
**C — Feed sem envelope** (a linha aponta para o registo vivo): menor armazenamento, mas muda a semântica do feed e exige alterar clientes; **não proposta agora**.
**D — Só um trabalho em segundo plano** (sem alterar escritas): mais simples de acrescentar, mas deixa janelas de crescimento e um segundo mecanismo a vigiar. Aceitável como complemento para o backfill.

## Proposta (A + B + backfill)
1. **Migração aditiva:** índice `ix_vault_changes_record (vault_id, record_type, record_id, store_version)` e coluna `vault_state.min_cursor bigint NULL`. Sem apagar nada, `Down` inofensivo (remove os dois).
2. **Código:** compactação em `AppendChangeAsync` (mesma transação, nível de isolamento já usado); purga de tombstones antigos em lotes (`TOP n`, em serviço de fundo com configuração `PocketVault:Vault:TombstoneRetentionDays`); `ReadChangesAsync` devolve «resync necessário» se `since < min_cursor`; endpoint `410` com problema tipado `resync-required`; clientes Desktop/extensão tratam o 410 pelo caminho de snapshot (**a verificar com teste de ponta a ponta antes de ativar**).
3. **Backfill:** operação explícita, depois de backup/restauro verificado (drill `Run-BackupRestoreDrill.ps1`), em lotes pequenos fora de horas: apagar linhas com `store_version` inferior à máxima da sua chave. Medir antes/depois (linhas e bytes de `vault_changes`).
4. **Quota:** com o invariante «≤ 1 linha por registo», o histórico passa a ser ≤ 1× os registos vivos. Duas escolhas: (i) **não contar** (documentar que a quota do utilizador é lógica e o servidor reserva até ≈ 2× de armazenamento físico) ou (ii) **contar** o envelope do feed na quota. Recomendo (i) com monitorização, por ser o contrato atual da quota («registos vivos»), mudando-se só se o alojamento tiver limite apertado.
5. **Chave primária:** acrescentar `PRIMARY KEY (vault_id, store_version, record_id)` ou índice único, **só depois** do backfill (a compactação já garante unicidade lógica); decisão separada.

## Riscos e mitigação
- Cliente com cursor antigo após a purga de tombstones → 410 e resync (já suportado em princípio; testar). Janela configurável.
- Perda irreversível de versões intermédias: é o objetivo, mas **não há desfazer** sem backup; por isso o backfill só depois de backup/restauro verificado.
- Concorrência: o `DELETE` por chave corre na transação serializável já usada; medir deadlocks com os testes de carga (`Run-ContainerLoadTest.ps1`, escrita pesada).
- Documentos (`document_contents`) e quota global não mudam.

## Plano de validação (quando aprovado)
Testes de integração com SQL real: compactação mantém uma linha por chave; leitura incremental por cursor antes/depois devolve o mesmo estado final; tombstones expirados forçam 410; snapshot + feed reconstroem o cofre; eliminação de registo não deixa envelopes; carga de escrita sem aumento de deadlocks. Ensaio da migração e do backfill num backup restaurado (`ProductionMigrationRehearsal`). Atualizar `docs/vault-format.md` se o contrato do feed mudar (resposta 410), ADR e `docs/current-status.md`.

## Decisões pedidas ao proprietário
1. Aprovar A + B (compactação em linha + janela de tombstones)? Janela: 90 dias?
2. Quota: (i) não contar o feed (recomendado) ou (ii) contar?
3. Backfill: janela de manutenção e responsável (exige backup/restauro verificado antes).
