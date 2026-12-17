- **GitHub, CI, releases e publicação (T28, 2026-11-11, preparação local):** [plano de organização](github-organization-plan-2026-11-11.md) · [rascunho do PR único](github/pr-description-draft.md) · [labels](github/labels.json) e [sementes de issues](github/issues-seed/README.md) · [processo de release](github/release-process.md) · [revisão dos workflows de release](github/release-workflows-review-2026-11-11.md) · [auditoria de prontidão para publicação](github/public-readiness-audit-2026-11-11.md) · [CHANGELOG](../CHANGELOG.md) · [SECURITY.md](../SECURITY.md). Nada disto está aplicado no GitHub (gates G1–G4).
# Documentação PocketVault

- **Modernização integral (2026-11):** plano · [registo de execução](modernizacao-integral-execucao-2026-11-07.md) · [matriz de persistência EF/LINQ](persistence/migration-matrix-2026-11-07.md) · [ADR-0066](decisions/ADR-0066-persistencia-ef-core-e-linq.md) · [auditoria GitHub](github-audit-2026-11-10.md) · [passagem técnica (rascunho)](handoff-tecnico-2026-11-10.md) · [inventário de consolidação](consolidation.md). Contribuir: [CONTRIBUTING.md](../CONTRIBUTING.md).
- **Centro de Ajuda — fase prioritária do beta (2026-11-11, rascunhos):** catorze artigos em `draft` (confiança e segurança, beta e demonstração, guias de migração, FAQ e glossário) listados em [content-plan](help-portal/content-plan.md) e [progress](help-portal/progress.md); nada publicado.
- **Textos legais e custódia de licenças (2026-11-11, rascunhos v0.2):** [textos legais do beta](legal/README.md) (termos, privacidade, cookies, reembolsos/disputas, aviso legal — atualizados para demonstração académica em Stripe Sandbox e para as decisões do proprietário; **não publicar**, aguardam dados do proprietário, resultado da revisão de segurança e validação jurídica) · [ADR-0073 custódia da chave PVLL](decisions/ADR-0073-custodia-da-chave-das-licencas-lifetime-local.md) (proposta) · [desenho do serviço de assinatura](licensing-signing-service-design-2026-11-11.md) · [checklist de produção](production-readiness-2026-11-11.md).

- [Decisões comerciais e extensão local — 2026-10-22](commercial-and-extension-decisions-2026-10-22.md): fonte atual para preços, quotas, lugares, desconto Lifetime e modos local/Cloud, distinguindo direção e implementação.

- [Fase 2D — administração e evidência](admin-phase2d-2026-10-11.md); [provisionamento](admin-provisioning.md).

- [Fase 2C — persistência e evidência](commercial-phase2c-2026-10-11.md).


## Começar aqui

1. [Produto](product.md): decisões confirmadas e condições ainda abertas.
2. [Estado atual](estado-atual.md): o que existe e o que falta.
3. [Continuidade](handoff.md): ponto de retoma e alterações locais.
4. [Roadmap](roadmap.md): próximos trabalhos.

## Modelo comercial — revisão de 2026-10-11

- [Auditoria](commercial-model-audit-2026-10-11.md): estado real, diferenças, riscos e decisões pendentes.
- Pedido integral: Free, Lifetime Local e Pro Cloud.
- [Arquitetura do backoffice](backoffice-architecture-2026-10-11.md): catálogo dinâmico, administração segura e consumidores.
- Plano técnico: fases e testes após aprovação.

- [Fase 2A — implementação/evidência](licensing-phase2a-2026-10-11.md): regras puras, testes e limites.

- [Fase 2B — catálogo e cálculo](commercial-phase2b-2026-10-11.md): implementação, testes e decisões.

## Guias

- [Visão geral](overview.md): mapa dos projetos.
- [Site e publicação](marketing-site.md): pacote público e MonsterASP.
- [GitHub](github-workflow.md): branches, PRs e organização.
- [Diário recente](current-status.md): alterações desta fase.

## Referência técnica

[Arquitetura](architecture.md), [invariantes](security-invariants.md), [ameaças](threat-model.md), [formato](vault-format.md), [dependências](dependencies.md), [testes](testing-strategy.md), [ADRs](decisions/) e [SECURITY.md](../SECURITY.md).

[Arquivo](archive/) e relatórios datados preservam a história. Não são instruções para reverter decisões mais recentes. Consultar os documentos de entrada antes de interpretar descrições antigas.
