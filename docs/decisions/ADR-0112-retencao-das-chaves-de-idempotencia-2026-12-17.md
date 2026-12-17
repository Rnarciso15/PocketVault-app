# ADR-0112 — Retenção das chaves de idempotência (2026-12-17)

**Estado:** aceite e implementado localmente; sem migração (o índice `ix_write_idempotency_created` e a permissão `DELETE` já existiam).

## Contexto
`write_idempotency` (ADR-0036) guarda uma linha por escrita para a poder repetir com segurança se a resposta se perder. `IIdempotencyStore.PurgeAsync` existia mas **nada o chamava**: no soak de 4 h a tabela chegou a 724 000 linhas e só crescia.

## Decisão
- `IdempotencyRetentionService` (hospedado, de hora a hora) apaga as chaves com mais de `PocketVault:Vault:IdempotencyRetentionHours` (**168 h**, mínimo **24 h**; valores abaixo do mínimo são elevados).
- Em **lotes de 2 000**, do mais antigo para o mais recente, no máximo 500 lotes por execução, para não bloquear as escritas com um DELETE enorme. `PurgeAsync` ganha o parâmetro `maximum` (omissão: sem limite, comportamento anterior).
- Racional do prazo: uma chave só repete uma escrita cuja resposta se perdeu (segundos a minutos). Passados 7 dias o cliente gera outra chave; reutilizá-la depois disso conta como uma operação nova, o que é o comportamento esperado.
- Também apaga entradas «em curso» (`response_status = 0`) abandonadas há mais do que o prazo.

## Consequências e limites
- Sem alteração de esquema nem de formato; reversível retirando o serviço.
- Não medido em carga: o ganho foi verificado só por teste de integração (lote, ordem, mínimo). Convém repetir um soak e comparar a contagem da tabela.
- Não resolve outras tabelas sem purga (a rever em R11).
