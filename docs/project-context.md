# Contexto do projeto

> **Correção de auditoria — 2026-10-15:** o caminho de snapshot recovery também aplica o enforcement 3B; entradas Premium sem Lifetime são recusadas antes do preflight e revalidadas antes da promoção. Sem alteração à atomicidade do SQLite ou ao contrato de sync. Ver `licensing-phase3b-2026-10-15.md`.


> **Estado atual — 2026-10-15:** Fases 2A–2E e 3A–3B implementadas localmente. Lifetime Local é aplicado às mutações Premium Desktop; o keyring de release está vazio e não há emissão comercial real. O produto não está declarado pronto; auditoria por componente, extensão/browser, MSI instalado, acessibilidade, sync ponta a ponta e operação comercial/host continuam pendentes. Sem push/deploy/produção.

PocketVault: Desktop Windows com cofre local cifrado e uma versão Web alojada sincronizada. Cloudflare ou MonsterASP será escolhido pelo proprietário; G4/VPN não são requisitos de produto. Decisão atual: [ADR-0046](decisions/ADR-0046-desktop-local-web-sincronizada-e-alojamento.md).


Desktop: .NET 10, WPF e SQLite local em `%LOCALAPPDATA%\PocketVault`. Web/Server: ASP.NET Core e SQL Server. A composição Web usa SQL Server; SQLite não é provider da versão Web. As stores preservam payloads cifrados opacos. O código e os testes de integração Web foram migrados localmente; migração da base PostgreSQL existente, cutover, permissões de runtime no host e deployment continuam separados e pendentes.

Site de marketing em `marketing/`, separado do cofre Web. Marca P azul, português/inglês e claro/escuro. Grátis/Pro conforme [produto](product.md), licença e MSI ainda pendentes. A Alpha usa só dados sintéticos conforme SECURITY.md.

[Estado](estado-atual.md), [roadmap](roadmap.md), [arquitetura](architecture.md), [invariantes](security-invariants.md) e [continuidade](handoff.md). Contextos anteriores preservados em [arquivo](archive/).
