# ADR-0055 — Pack Família Pro Cloud e limites de implementação

**Estado:** requisito comercial aprovado; implementação de cobrança e partilha pendente. **Data:** 2026-10-20.
**Relacionadas:** ADR-0040, ADR-0046, ADR-0048, ADR-0053.

## Contexto

O proprietário aprovou um pack Família Pro Cloud com preço e gestão central pelo titular. Pediu também um cofre familiar partilhado. A direção atual do ADR-0040 mantém isolamento criptográfico entre contas e declara partilha fora de âmbito até existir desenho por utilizador, ADR de formato, migração e testes de compatibilidade. A cobrança comercial também não dispõe de estado de subscrição nem processador de pagamentos.

## Decisão

1. Preço aprovado: 4,99 €/mês ou 49,99 €/ano. Revisão confirmada em 2026-10-22: titular + 4 membros (5 contas), 10 GB partilhados; substitui os três lugares originais. Cada membro adicional: 1,49 €/mês ou 14,99 €/ano, sem aumentar quota automaticamente. O titular deverá gerir membros e subscrição. Ver [decisão comercial atual](../commercial-and-extension-decisions-2026-10-22.md); catálogo/persistência continuam por atualizar e validar.
2. Os valores ficam representados no catálogo comercial tipado. A disponibilidade permanece `false`; preços não concedem direitos e não autorizam compra, checkout ou cobrança.
3. A landing apresenta valores PT/EN e explica que cofre partilhado e acesso familiar estão planeados e ainda indisponíveis.
4. O produto deve suportar cofre partilhado, mas **não se implementa ainda acesso cruzado entre contas**. ADR-0040 mantém-se vigente até um novo ADR de criptografia/formato passar revisão de segurança, migração versionada, backup cifrado pré-migração e testes de compatibilidade com versões existentes. Não se inventam primitivas, envelopes, grants ou derivação de chave.
5. A direção de pagamentos é Stripe, exclusivamente server-side e primeiro em Sandbox. Ainda não se adiciona SDK nem se cria endpoint executável, porque não existe store de subscrições/membros, ledger idempotente de webhook, migração explícita ou política aprovada de cancelamentos, falhas, impostos e prorrata. A implementação deve usar Prices allowlisted no servidor, autorizar o titular, processar raw-body com assinatura/verificação e deduplicação persistente e nunca conceder direitos pelo redirect de sucesso.
6. Checkout live, chaves live, migrações em bases existentes, deployment e cobranças reais permanecem fora de autorização.

## Consequências

A landing e o catálogo podem refletir a direção comercial sem anunciar disponibilidade. A família não pode ainda comprar nem partilhar dados. A próxima fase de cobrança deverá começar pelo modelo persistente e política de ciclo de vida, com testes isolados e sandbox; cofre partilhado segue trabalho criptográfico independente e os gates do ADR-0040.

## Emenda — quota Cloud partilhada — 2026-10-22

O proprietário confirmou que a quota Pro Cloud da oferta Família é uma bolsa comum gerida no âmbito familiar, não uma quota individual por membro. O consumo tem de ser agregado no servidor e reservado de forma transacional/idempotente para impedir que pedidos concorrentes excedam a capacidade. A capacidade exata continua a vir do catálogo aprovado; esta emenda não a define nem concede direitos. A quota partilhada não dá ao titular acesso aos vaults pessoais dos membros. O plano continua indisponível até persistência de direitos, controlo de lugares e operações de quota estarem implementados e validados.

## Evidência

A especificação aprovada e os limites de cobrança estão em `documento interno`. Plano: `documento interno`.

## Emenda — conta e autorização individual dos membros — 2026-10-24

A ADR-0061 exige conta PocketVault e autenticação inicial online para ativar/associar Family. Cada membro mantém a sua conta individual e necessita de membership explícita/ativa para receber direitos. Family não concede acesso do titular aos cofres pessoais de membros nem partilha automaticamente chaves/documentos/cofres. A quota familiar comum continua separada da autorização criptográfica. Memberships, controlo de lugares, ledger de quota e billing ainda não existem operacionalmente; não disponibilizar o plano até esses gates e a política de pagamentos estarem validados.
