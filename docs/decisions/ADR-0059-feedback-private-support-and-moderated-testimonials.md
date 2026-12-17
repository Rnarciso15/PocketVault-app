# ADR-0059 — Feedback privado, suporte mínimo e testemunhos moderados

**Estado: aprovado pelo proprietário e implementado localmente; não ativado em produção.** Data: 2026-10-23.

## Contexto

O PocketVault precisa de recolher problemas, sugestões e avaliações para orientar o produto, sem transformar a aplicação num CRM ou publicar conteúdo privado. O painel administrativo já tem autenticação, permissões, MFA recente, antiforgery e persistência SQL Server. A landing estática não pode apresentar testemunhos fictícios nem manter um testemunho retirado em cache.

## Decisão

Usar um único módulo de feedback para submissões, avaliações multidimensionais e pedidos de suporte. A submissão pública é privada por defeito; o comentário só pode surgir na landing após consentimento explícito, aprovação administrativa e enquanto o consentimento estiver ativo. A retirada usa um código aleatório entregue apenas no recibo e guardado apenas como hash; a landing é renderizada no servidor com `no-store` quando existem testemunhos.

Reutilizar SQL Server, o painel `/admin`, `CustomerSupportRead`/`CustomerSupportOperate`, MFA recente para eliminar, publicar e exportar, antiforgery, rate limiting e SVG/HTML sem dependência de gráficos. Os indicadores são agregados no servidor; mostram contagens válidas, excluem "não aplicável" e qualificam a amostra voluntária. A recolha pública fica desativada por defeito em produção até configuração operacional explícita.

## Alternativas consideradas

- Formulários externos ou email: menos integração, sem moderação, contexto ou retenção verificável.
- Sistema separado de questionários/helpdesk: duplica identidade, dados e manutenção; excede o âmbito.
- Publicar todos os comentários: rejeitado por privacidade, risco de abuso e qualidade.
- Biblioteca de gráficos: rejeitada nesta fase; SVG e tabelas textuais satisfazem o caso sem nova dependência ou concessão CSP.

## Consequências

Há uma migração SQL explícita, uma política de retenção configurável ainda provisória e configuração externa opcional de SMTP. Não há identificação garantida de participantes únicos, deduplicação, respostas dentro da aplicação, anexos, classificação semântica ou envio de email real nos testes. Métricas não representam o mercado nem provam causalidade. A operação deve definir retenção/RGPD, contacto responsável, SMTP, backup/restauro e ativar `Feedback:PublicSubmissionEnabled` antes de disponibilizar os formulários.

## Evidência

- `docs/feedback-backend-2026-10-23.md`
- `docs/public-feedback-ui-2026-10-23.md`
- `docs/academic/feedback-and-evaluation.md`
- Testes unitários, HTTP e SQL LocalDB sintéticos associados a `Feedback`; validação browser registada em `artifacts/feedback-module-20261023/` e `artifacts/admin-feedback-20261023/`.
