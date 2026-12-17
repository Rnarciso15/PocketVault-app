# ADR-0052 — SQL Server para Web/Server e SQLite local no Desktop

> **Atualização de deployment — ADR-0056, 2026-10-21:** SQL Server continua escolhido, mas o antigo gate Recovery Secrets/DPAPI LocalMachine foi substituído por configuração ASP.NET Core externa. As afirmações seguintes sobre esse gate são históricas; continuam pendentes confirmação de variáveis, conectividade SQL, key ring, backup/restauro e limites no painel MonsterASP.

**Estado:** aceite pelo proprietário em 2026-10-17 e reafirmado em 2026-10-18. Atualização de implementação local em 2026-10-19: persistência Web/Server e preflight usam exclusivamente Microsoft.Data.SqlClient/SQL Server; SQLite permanece no Desktop. A migração de dados e o cutover operacional não estão autorizados por este ADR.

## Decisão

1. A persistência da aplicação Web/Server deve usar Microsoft SQL Server. O destino de alojamento escolhido é MonsterASP.NET.
2. O Desktop continua WPF com persistência SQLite local.
3. A Web usa SQL explícito e Microsoft.Data.SqlClient. O schema versionado tem migração explícita e readiness read-only no arranque.
4. Nenhuma alteração de dados alojados, configuração de produção, `PublishProfiles`, DNS, publicação ou escrita fica autorizada por este ADR. Esses passos exigem plano, backup/restauro, testes no alvo, rollback e gates próprios.
5. Rever versão/edição de SQL Server, plano/limites, connection strings locais/remotas, backups, retenção e suporte de deployment diretamente com documentação/ambiente do fornecedor antes da operação.

## Consequências

O provider SQL Server foi integrado localmente, com testes sintéticos no LocalDB. A suite HTTP/serviços antiga foi retirada e a sua cobertura ainda precisa de ser reposta sobre SQL Server; não afirmar paridade integral. Esta decisão fixa o requisito de persistência Web em SQL Server; não afirma compatibilidade operacional com MonsterASP, sync/disponibilidade pública, nem autoriza migração de dados ou cutover. Ver [inventário de transição](../monsterasp-sqlserver-transition-inventory-2026-10-17.md) e plano executado.

## Emenda — pré-produção Free, 2026-10-21

A documentação pública atual do fornecedor anuncia MSSQL 2025 e uma base de 1 GB no Free; a página de criação de base classifica Free para desenvolvimento/hobby e sem backup diário. Isto confirma a disponibilidade documental de SQL Server e o limite, não uma conta/painel real nem compatibilidade operacional do PocketVault. O uso do Free nesta fase está limitado pelo proprietário a dados sintéticos. O SQL provider permanece `Microsoft.Data.SqlClient`; não se introduzem EF Core ou PostgreSQL.

O pacote Release local foi criado, mas Production ainda não está operacionalmente aprovado. A ADR-0032 exige Recovery Secrets protegidos por DPAPI LocalMachine, provisionados no alvo e com ACL de identidade IIS; as capacidades de provisionamento e persistência do painel MonsterASP Free ainda não foram confirmadas. Nenhum pacote foi enviado, schema migrado, domínio alterado ou dado real usado. Ver [pré-produção MonsterASP](../monsterasp-free-preproduction.md).

## Atualização de evidência — 2026-10-21

As páginas públicas atuais do MonsterASP indicam IIS com ASP.NET Core .NET 10, plano Free com uma base MSSQL de 1 GB e MSSQL 2025; a documentação de criação classifica a base Free como adequada a desenvolvimento/hobby e indica ausência de cópias diárias. Esta evidência confirma disponibilidade anunciada, não valida limites de ligação, desempenho, continuidade de serviço, recuperação ou adequação a dados pessoais. Manter SQL Server e `Microsoft.Data.SqlClient`; não adicionar EF Core ou PostgreSQL.

A publicação continua bloqueada até verificar no painel do titular as políticas de ligação e o provisionamento Recovery Secrets definido na ADR-0032 (DPAPI LocalMachine, identidade e ACL IIS). Nenhuma base remota foi contactada nesta fase.

## Alternativas

- Manter Cloudflare Workers/D1/R2 como destino: hipótese anterior, substituída pela instrução atual do proprietário.
- Converter imediatamente para EF Core: não aprovado; exige comparação e prova antes da escolha.
