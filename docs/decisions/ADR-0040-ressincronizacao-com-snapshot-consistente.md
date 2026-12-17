# ADR-0040 — Ressincronização com snapshot consistente

**Estado:** aceite, implementação parcial · **Data:** 2026-10-02  
**Relacionadas:** ADR-0031, ADR-0037, ADR-0038, ADR-0039

## Decisão

Quando o cursor não puder ser aplicado, o Desktop não enumera simplesmente os registos actuais. O Server deve criar
um snapshot identificado, com a posição `StoreVersion` capturada na mesma transacção de leitura, e paginar os envelopes
activos dessa visão. Depois de receber todas as páginas, o cliente lê o change log estritamente depois dessa posição e
só então troca a projecção local numa transacção, preservando a outbox.

O token de snapshot é opaco, limitado ao cofre/bearer, expira depressa e não contém plaintext nem chaves. Cada página
tem limite explícito; uma página inválida, expirada ou incompleta aborta a recuperação sem mudar o cofre local.

## Consequências

- Uma lista de registos actual não é aceite como substituto de snapshot, porque pode conter revisões posteriores à
  posição capturada.
  `REPEATABLE READ`, para que a posição e os envelopes sejam da mesma visão, e a leitura é paginada por token.
- O cliente valida e acumula todas as páginas e só depois lê a história posterior à posição do snapshot; um token
  desaparecido, página inválida, repetida ou incoerente aborta antes de alcançar o armazenamento local.
- O cliente troca a projeção, tombstones e cursor numa só transação SQLite. A outbox é mantida; se tiver uma intenção
  pendente ou em conflito, a troca aborta sem qualquer escrita local. Não há last-write-wins.
- A Fase 4 não declara sincronização ponta-a-ponta pronta: falta compor este caso de uso no host Desktop e exercitar
  a recuperação por HTTP com credencial real, lock e reinício. A cobertura HTTP do contrato do Server não substitui
  esses testes de recuperação ponta-a-ponta.
