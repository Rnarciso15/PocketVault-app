# PocketVault — Patch textual para documentos canónicos B2

**Estado:** proposta não aplicada. Preparada na worktree oficial em 2026-10-25. Não copiar para outra worktree sem confirmar o respetivo owner e autorização.

Este patch alinha a especificação de 2026-10-22 e as decisões comerciais/extensão que não existem nesta worktree. Os valores aprovados pelo proprietário são registados em `docs/product.md`; o contrato de quota continua proposta técnica, não implementação.

## A. Especificação `2026-10-22-customer-accounts-and-cloud-plans-design.md`

### Substituir o âmbito de fases pela seguinte redação

> **Fase B — Cloud e conta (divisão de execução):** a B1 integra guards de identidade, ownership, scopes e entitlement fail-closed. A B2 compreende a área de conta, apresentação server-side dos direitos e quota individual Cloud. Esta divisão em B1/B2 organiza a execução e não altera a ordem ou os critérios de segurança da Fase B.
>
> **Fase D:** checkout Stripe, billing, subscrições e políticas comerciais de termo, tolerância, downgrade, leitura/exportação e retenção. A janela provisória de 30 dias de leitura/exportação Web pós-termo permanece requisito pendente de decisão na Fase D; não é comportamento implementado nem compromisso final.
>
> **Fase E:** memberships, convites, gestão familiar e quota agregada Família. A Família tem cinco contas no total, incluindo o titular, e capacidade agregada proposta/aprovada de 10 GB decimais (10 000 000 000 bytes), sem implementação nesta fase.

### Substituir capacidades e elegibilidade pela seguinte redação

> Pro Cloud: 5 GB decimais = 5 000 000 000 bytes por conta. Família: 10 GB decimais = 10 000 000 000 bytes agregados para cinco contas totais, incluindo o titular. Free e Lifetime Local não incluem capacidade Cloud. 1 GB decimal corresponde a 1 000 000 000 bytes; GiB binário corresponde a 1 073 741 824 bytes e não deve ser apresentado como GB.
>
> A extensão local, PVCE, recuperação de chaves/conteúdo e alterações criptográficas estão fora da B2. Estas decisões comerciais não ativam checkout, direitos Cloud em produção ou fonte persistente de entitlement.

### Acrescentar nota de estado do contrato de quota

> A contabilização lógica versionada, reservas por AccountId, idempotência, reconciliação e recuperação SQL/filesystem constituem proposta técnica para revisão. Não são garantias atualmente implementadas. Permanecem por decidir retenção, versões/tombstones elegíveis para GC, limites por operação e simultaneidade, lease/expiração e semântica após termo/downgrade. Não eliminar dados automaticamente em downgrade; bloquear novas escritas que excedam a quota após aprovação do contrato.

## B. `commercial-and-extension-decisions-2026-10-22.md`

Acrescentar em “Decisões aprovadas / direção atual”:

> **Emenda do proprietário, 2026-10-25:** Pro Cloud inclui 5 GB decimais (5 000 000 000 bytes). Família inclui 10 GB decimais agregados (10 000 000 000 bytes) para cinco contas no total, incluindo titular. Free e Lifetime Local não incluem Cloud. B2 cobre quota individual; quota agregada Família pertence à Fase E. Stripe/billing/subscrições e políticas de termo/downgrade pertencem à Fase D. Extensão local, PVCE e alterações criptográficas ficam fora da B2. Esta emenda não altera preços, elegibilidade ou funcionalidades não listadas e não significa ativação no runtime.

Acrescentar em “Pendências”:

> A janela provisória de 30 dias de leitura/exportação Web pós-termo continua requisito pendente para decisão na Fase D, não política implementada/final. Retenção fica inalterada até decisão expressa; downgrade não apaga dados automaticamente. O contrato técnico de bytes/reservas/lease permanece proposta por validar.

## C. Referência Família `2026-10-20-family-plan-and-billing.md`

Se este documento voltar a ser a especificação ativa, acrescentar nota de precedência:

> **Atualização do proprietário, 2026-10-25:** prevalecem cinco contas no total (titular incluído) e 10 GB decimais agregados. O valor anterior de três contas é histórico e não deve ser usado como regra atual. Memberships, convites e quota agregada pertencem à Fase E; billing e subscrições pertencem à Fase D. Até atualização desta fonte no seu checkout autorizado, consultar `docs/product.md` na worktree oficial como registo desta emenda.

## Motivo para não aplicar às fontes originais

Os três caminhos acima não estão presentes na worktree oficial. Foram observados em outras worktrees, que permanecem sem alteração; ownership/integração não foram autorizados. A aplicação deve ser feita pelo owner após revisão. Este documento é patch textual para discussão, não substitui nem copia as fontes originais.
