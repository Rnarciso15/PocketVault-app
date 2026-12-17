# Inventário de transição MonsterASP.NET / SQL Server — 2026-10-17

> **Atualização — 2026-10-19:** a conversão local do runtime Web, adaptadores, provisionador e preflight para SQL Server foi implementada; a cópia da réplica só publica ficheiro cifrado. Este inventário regista a avaliação anterior e não substitui a decisão atual de provider. Suite Web restante: 221 testes passaram em LocalDB; a cobertura HTTP/serviços removida com o fixture antigo precisa de reconstrução. Não houve migração de dados nem operação em alojamento.

## Decisão e limite

O proprietário indicou MonsterASP.NET + SQL Server como destino da aplicação Web/Server. Isto altera a direção anterior (Cloudflare ou MonsterASP por escolher), mas não autoriza migração, publicação, criação de base alojada, acesso ao painel, DNS, alteração de `PublishProfiles` ou operação no HP G4. A aplicação Desktop continua WPF + SQLite local. Este documento é investigação de arquitetura e operação, não plano aprovado de migração.

## Estado observado no código


## Diferenças que exigem trabalho próprio

1. Escolher provider e modelo: comparar provider SqlClient com SQL explícito contra EF Core Code First. Incluir manutenção, suporte da versão do SQL Server no alojamento, custo de migração, performance e superfície de dependências/native assets.
2. Reconceber cada DDL e query: UUID/GUID, `bytea`/`varbinary(max)`, `jsonb`, timestamps/time zones, identity/sequences, índices/constraints, valores de retorno, upsert e locking/concorrência têm semânticas diferentes.
3. Reescrever controlo de transações e idempotência sob o isolamento/locking real de SQL Server, cobrindo conflitos concorrentes e atualização de snapshots.
4. Definir estratégia versionada de migrações e bootstrap. O startup atual tem guardas de readiness e comandos explícitos; não ativar migração automática nem executar DDL em produção.
5. Separar configurações: MonsterASP recomenda connection string **local** entre website e DB no mesmo plano; string remota apenas para desenvolvimento externo com acesso remoto ativado. Segredos devem vir de configuração operacional protegida, nunca de `PublishProfiles` versionados ou de output publicado.
7. Confirmar disponibilidade de SQL Server, versão/compatibility level, limite de base de dados/armazenamento, conexões, jobs, restrições de hosting Windows/IIS, processo de Web Deploy/ZIP, TLS, plano e retenção no painel escolhido. Nada disso foi verificado numa conta ou instância real.

## Backups — oportunidade de simplificação sem reduzir invariantes

Separar dois planos de recuperação, sem misturar os formatos:

- **Desktop:** manter backup exportado do cofre cifrado no formato aprovado, validação profunda antes de qualquer migração/restauro e cópia guardada em local separado. Não substituir por snapshot SQL ou por cópia de `vault.db` sem o protocolo existente.
- **Server:** se o plano contratado incluir backups diários Premium, confirmar cobertura, frequência, retenção, localização e recuperação com o fornecedor; criar e descarregar um `.bak` manual antes de alterações de esquema/cutover e manter cópia fora da conta. O fornecedor diz que o restore substitui o conteúdo atual, pode gerar safety backup e que os backups diários antigos são removidos automaticamente, sem prazo de retenção identificado na documentação consultada. Exigir ensaio de restauro isolado e RPO/RTO antes de depender do serviço.
- No plano Free, a documentação consultada manda criar e descarregar backups regularmente; não assumir backup diário incluído. BACPAC não é restaurado diretamente no host: a documentação indica importar localmente e gerar `.bak`. A versão do SQL Server que cria o `.bak` não pode ser mais recente que o destino.
- Não remover backup pré-migração cifrado/validado, staging, validação de integridade, backups de rollback ou retenções protetoras do Desktop para simplificar operação do SQL Server. São fronteiras distintas.

Esta simplificação é organizacional/runbook: um calendário e checklist por sistema, cópia offsite, owner e ensaio rastreável. O detalhe operacional, plano contratado, retenção, RPO/RTO, custo e alertas não foi confirmado. Fontes oficiais do fornecedor: [ASP.NET Core com MSSQL](https://help.monsterasp.net/websites/frameworks/aspnet-core-with-mssql), [connection strings](https://help.monsterasp.net/databases/mssql/connection-string), [backups MSSQL](https://help.monsterasp.net/databases/mssql/backup), [restauro MSSQL](https://help.monsterasp.net/databases/mssql/restore).

## Sequência recomendada para fase futura

1. Atualizar ADR/arquitetura com a nova decisão de destino e escolher provider após spike comparativo isolado.
2. Criar matriz inventariada de todos os stores, SQL statements, migrações, constraints e transações atuais, mapeados para equivalentes SQL Server.
3. Construir prova de conceito em SQL Server local descartável/sintético; medir queries hot paths e concorrência.
4. Implementar adapter e migrações incrementais com testes dos fluxos de auth, admin, registos cifrados, sync, idempotência e snapshots.
5. Definir migração de dados (se necessária), cópia/consistência, plano de rollback e prova de restauro, antes de qualquer destino real.
6. Validar pacote de publicação e segredos em artefacto isolado, sem sobrescrever `PublishProfiles`; só planeamento agora.

## Resultado desta fase

Nenhuma conexão ou escrita foi feita em MonsterASP. Nenhuma base SQL Server foi criada/migrada. Nenhum DDL, package, ORM, provider, workflow de deploy ou perfil de publicação foi alterado por este inventário.
