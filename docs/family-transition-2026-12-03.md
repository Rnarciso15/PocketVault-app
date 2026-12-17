# Transição dos dados familiares históricos — 2026-12-03

Decisão de produto (2026-12-02): a Família deixa de existir, sem substituto gratuito; só há contas individuais.

## Mecanismo

Migration aditiva `20261203000100_EndHistoricFamilyGroups` (`src/PocketVault.Web.Infrastructure/SqlServer/Migrations`):

1. revoga os convites familiares ainda abertos;
2. termina as pertenças ativas (`ended_reason = 4`, grupo dissolvido);
3. dissolve os grupos ativos (`dissolved_reason = 3`, `revision + 1`);
4. acrescenta uma linha imutável `group-dissolved` em `family_audit` por grupo (sem ator).

## Garantias

- Nenhuma linha é apagada; `accounts`, cofres, elementos, sessões, dispositivos e quotas individuais não são alterados.
- Nenhuma propriedade de dados é transferida entre utilizadores: cada conta mantém o seu cofre.
- Idempotente (só atua em grupos ainda ativos). `Down` é intencionalmente vazio: reativar um grupo exigiria decidir de novo propriedade e quotas.
- As tabelas `family_*` ficam como arquivo histórico. O código que as usava (serviços, endpoints, UI, e-mails) foi removido; a eliminação de conta já não depende delas.
- O ensaio `ProductionMigrationRehearsalTests` confirma sobre dados sintéticos: só mudam `family_groups/memberships/invites/audit` e o histórico EF; sem grupos, pertenças ou convites ativos no fim; contas e linhas familiares preservadas.

## Pendente (não executado)

- Aplicação em produção: só com backup, gate de restauro e autorização explícita (fora desta fase).
- Remoção física das tabelas `family_*`: migration futura própria, depois de um período de arquivo.
