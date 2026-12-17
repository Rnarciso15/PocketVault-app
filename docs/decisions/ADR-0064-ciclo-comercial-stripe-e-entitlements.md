# ADR-0064 — Ciclo comercial Stripe, entitlements e prova PVCE

**Estado:** aceite como direção técnica para implementação local e Sandbox; **não** autoriza cobrança, chaves de produção, migração operacional nem publicação.
**Data:** 2026-11-05 · **Relacionadas:** ADR-0048, ADR-0051, ADR-0055 (billing), ADR-0057, ADR-0060, ADR-0061. Detalhe em [commercial-stripe-lifecycle-2026-11-05.md](../commercial-stripe-lifecycle-2026-11-05.md).

## Contexto

O webhook existente só prolongava o período em `invoice.paid` a partir do payload, sem reconciliação, sem estado de pagamento/cancelamento, sem compra Lifetime e sem visão agregada de direitos. A Stripe não garante ordem de entrega e a API atual moveu campos usados pelo verificador.

## Decisão

1. **Separação em cinco camadas:** estado financeiro (Stripe) → estado comercial persistido (`billing_subscription_state`, `billing_lifetime_grants`) → entitlement efetivo (`AccountEntitlementResolver`) → prova apresentada aos clientes (PVLL/v1, PVCE/v1) → estado temporário offline (âncora local). Cada camada só lê a anterior.
2. **Eventos são gatilhos.** Eventos de subscrição/fatura disparam uma leitura direta da subscrição; o estado resulta de uma função pura idempotente e independente da ordem. A leitura faz-se fora de transações SQL e uma falha devolve 503 (a Stripe repete). Leituras mais antigas (instante do pedido) nunca repõem estado mais recente.
3. **O período pago vem de faturas pagas**, monotónico. Falha de pagamento e cancelamento não encurtam o período já pago nem dão tolerância; subscrição concorrente não substitui a paga.
4. **Lifetime Local** é pagamento único em modo `payment`, concedido apenas por sessão paga cujo montante, moeda e sessão coincidem com a tentativa criada pelo servidor; uma concessão ativa por conta. PVLL/v1 mantém-se inalterado e a concessão é a `ILifetimeLicenseIssuanceAuthority`.
5. **PVCE/v1** segue a especificação de 2026-10-24: binário canónico, ECDSA P-256/SHA-256/P1363, contexto de domínio, `expiresAt = min(validatedAt+7d, paidThrough)`. O emissor não está registado no host. A janela offline é *best-effort* (recuo de relógio > 5 min força revalidação) e nunca bloqueia unlock, leitura nem exportação.
6. **Reembolso e disputa** permanecem em revisão manual; as transições existem e estão testadas, mas só se ligam com política aprovada (`BillingRightsPolicyOptions`, desligada).
7. **Família não é ativada.** O resolvedor devolve sempre «não elegível» com o gate nomeado.

## Consequências

- O verificador passa a ler a subscrição no `parent` da fatura (API ≥ basil) e aceita mais tipos de evento; a lista no Dashboard tem de coincidir.
- Persistência adicional proposta (não aplicada) com gate G-SQL; billing continua fora do contrato de produção até decisão própria.
- A UI da conta e a administração ficam por implementar (G-UI, G-ADMIN); a API da conta está pronta.
- Não há alteração a cofres, formato de cofre, criptografia do cofre nem a PVLL/v1.

## Alternativas consideradas

- Confiar só no payload dos eventos: rejeitado (ordem não garantida; `past_due` avança o período corrente sem pagamento).
- Ordenar por `created` do evento: rejeitado (a Stripe desaconselha).
- Revogar acesso em `canceled/unpaid` imediatamente: rejeitado para períodos pré-pagos (ADR-0061); fica como política a decidir se mudar.

## Adenda — 2026-11-05 (tarde): fila de revisão manual e telemetria

Depois do primeiro ensaio real em Stripe Sandbox ([relatório](../stripe-sandbox-rehearsal-2026-11-05.md)):

- **Fila persistente de `ManualReview`.** Cada evento que termina em `ManualReview` abre, **na mesma transação**, um caso em `billing_review_cases` com um código de motivo estável (`RefundReceived`, `DisputeReceived`, `SubscriptionNotApplied`, `LifetimeAlreadyGranted`, `PaidLifetimeNotMatching`, `UniqueConstraintConflict`) e uma linha de auditoria imutável em `billing_review_case_audit` (trigger e grants só de INSERT). As transições (`StartReview`, `Resolve`, `Dismiss`, `Reopen`) são atómicas, com estado esperado e auditoria; o ator é sempre o administrador da sessão. **Resolver ou descartar um caso só regista a decisão: não altera direitos.** Revogações automáticas por reembolso/disputa continuam desligadas (`BillingRightsPolicyOptions`) até à aprovação da política (G-POLICY). Migração `20261105b_sqlserver_billing_review`, no mesmo âmbito do restante billing (fora do contrato de produção, G-SQL).
- **Violação de índice único** de concessão/estado: o evento fica gravado como `ManualReview` (`UniqueConstraintConflict`) em vez de 503 em ciclo.
- **Subscrição tardia** de outra subscrição que não alarga o período pago não religa nem faz recuar o estado.
- **Telemetria estruturada** (`IBillingTelemetry`): só tipos de evento, categorias e motivos constantes (EventIds 7101–7105 e contadores `PocketVault.Billing`); nunca payload, segredos, ids de cliente, emails nem mensagens de exceção.
- **Isolamento do Sandbox:** o comando de schema/semente e o arranque da composição exigem o Sandbox ativo, configuração Stripe de teste válida e a base alvo confirmada.

Pendente: alerta ativo sobre casos abertos, permissão administrativa própria (hoje reutiliza `CustomerSupportRead/Operate`) e revisão de segurança independente desta adenda.

- **Terceiro parecer (código novo):** uma segunda subscrição paga com período sobreposto fica fora do estado e abre um caso `ConcurrentSubscription` na fila (recuperação operacional: reenviar um evento depois do fim da primeira); eventos descartados não reescrevem `UpdatedUtc`; o Sandbox só liga em `Development`/`Testing`. Pendentes: `RevokedUtc` próprio antes de ligar revogações, sinal de eventos descartados, conflitos de índice na mesma transação, trigger de auditoria `AFTER UPDATE`, readiness das tabelas de revisão.
