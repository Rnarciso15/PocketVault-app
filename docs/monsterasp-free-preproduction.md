# Pré-produção Web no MonsterASP.NET Free

**Estado em 2026-10-21:** pacote IIS Release criado e smoke testado localmente com dados sintéticos. Não foi enviado ao MonsterASP, não houve migração nem ligação à base Free, e o host não está aprovado para dados pessoais ou comerciais. A publicação depende de gates operacionais e de segurança abaixo.

**Continuação da auditoria (2026-10-21):** o código do primeiro Owner requer agora `PocketVault__Auth__OwnerBootstrapCodeExpiresUtc` em formato ISO UTC round-trip (`O`), além de `PocketVault__Auth__OwnerBootstrapCode`. Prazo ausente, inválido, com offset não UTC ou expirado fecha o registo. `scripts/web-dev-secrets.ps1` gera um código de 32 bytes com prazo de 30 minutos. Testes locais do validator, onboarding SQL e backup/restauro LocalDB sintético passaram. Docker Desktop não está disponível; a suite SQL utilizou LocalDB local descartável. O pacote existente precede esta alteração e continua inválido para validação desta revisão.

**Revisão limpa local:** commit `68ce68d` (206 caminhos da consolidação Web/SQL Server/landing/testes) criado após restore/build, Integration 393 + 4 skips, Unit 1255 numa execução completa repetida, Web Integration 254, Node 70, migração/back-up/restore LocalDB. A árvore principal conserva alterações fora desta fase. Não foi ainda executado `dotnet publish` nem criado um ZIP desse commit limpo.

O ensaio LocalDB verificou a migração completa e o histórico depois de restaurar backup para a mesma base descartável. Isto valida SQL Server local, não as permissões de backup no painel MonsterASP. O Free não anuncia backup diário automático; confirmar no painel um procedimento de exportação e restauro suportado antes de qualquer migração nesse alojamento.

**Validação local após ADR-0056 (2026-10-21):** `dotnet restore`, build Release sequencial e suite completa passaram. A solução passou 1 912 testes; 4 testes de clipboard real foram ignorados por opt-in. `node --test tests/client/*.test.js tests/client/*.test.mjs marketing/tests/*.test.cjs` passou 70/70. O teste novo de primeiro Owner percorreu registo, recusa sem código, MFA TOTP e recusa de segundo Owner com SQL LocalDB descartável. A proteção TOTP foi testada com recriação do provider Data Protection; as suites SQL de schema, sessão e códigos de recuperação passaram. Política/estrutura do ZIP e smoke local passaram.

ZIP revisto local: `artifacts/monsterasp-free-preproduction-20261021-191518/PocketVault-MonsterASP-Free-preproduction.zip` (7 819 442 bytes), SHA-256 `bcf6e8640bb70cfa6da2be42255b1d94930cabd31fcbf7c7db37961ae6a7e275`, revisão-base `0bfb9ed`, `SourceWorkingTreeDirty=true`. Este é um artefacto de validação local de árvore suja, não um pacote publicável.

Medição local do ZIP extraído: .NET 10.0.11, Windows 10.0.26300, 30 segundos, 59 amostras repetindo `/`, `/en/`, `/health/live` e `/health/ready`; pico 42 655 744 bytes private e 94 023 680 bytes working set. Rotas/CSP passaram. Isto não comprova o limite de 256 MB no processo IIS MonsterASP. Nenhuma base remota foi contactada; key ring/recycle, variáveis do painel e limites no host ainda não foram verificados.

**Revisão da autenticação e arranque (ADR-0056, 2026-10-21):** a dependência de Recovery Secrets DPAPI LocalMachine/provisionador foi removida. O host lê a ligação runtime pela configuração ASP.NET Core e o comando de migração continua explícito. Isto resolve a falha de arranque causada pelo ficheiro ausente, mas não prova configuração do painel, key ring, conectividade SQL, consumo de memória ou compatibilidade do plano. O ZIP anterior citado abaixo foi gerado antes desta revisão e está obsoleto; reconstruir antes de qualquer ensaio autorizado.

## Arquitetura e rotas

Um website ASP.NET Core .NET 10 aloja a landing existente e a Web/API. Os ficheiros originais de `marketing/` são publicados sob `wwwroot/marketing/` sem alterar o conteúdo ou a política CSP:

| Rota | Comportamento |
| --- | --- |
| `/` | Landing em português de Portugal |
| `/en/` e `/en` | Landing em inglês |
| `/app` | Entrada da aplicação Web |
| `/vault` | Rota anterior do cofre; continua disponível |
| `/entrar` | Entrada na conta (desde 2026-11-06; `/vault` sem sessão redireciona para aqui) |
| `/criar-conta` | Criação de conta (mesmo documento que `/entrar` e `/vault`) |
| `/login` | Rota anterior de autenticação; continua disponível como nome antigo de `/entrar` |
| `/api/...` | APIs existentes, sem mudança de prefixo |
| `/health/live` | Resposta sem corpo `204` se o processo responde |
| `/health/ready` | Em Production só é alcançável depois de o arranque obter o lease de schema SQL; respostas não incluem configuração |

O middleware de segurança existente aplica cabeçalhos CSP; a landing também conserva a política meta mais estrita. No pacote smoke test, o HTML PT/EN, CSS e imagens foram obtidos na mesma origem. `/app` anónimo e `/vault` anónimo encaminham para `/login` com `Cache-Control: no-store`.

## Capacidades e limites do Free

As páginas oficiais consultadas em 2026-10-21 indicam um website, 5 GB de ficheiros, 256 MB dedicados e uma base de dados SQL Server Free de 1 GB. A página do produto indica SQL Server 2025 no alojamento e suporte a .NET/IIS; a documentação do Free classifica a base de dados para testes/desenvolvimento/hobby e não inclui backups automáticos diários. Estes valores e disponibilidade podem mudar; confirmar no painel imediatamente antes de qualquer ensaio. [Planos Windows](https://www.monsterasp.net/Windows-Hosting/), [MSSQL 2025](https://www.monsterasp.net/MSSQL-2025-Hosting/), [criação de base MSSQL](https://help.monsterasp.net/databases/mssql/create-database), [tecnologias suportadas](https://help.monsterasp.net/getting-started/first-steps/supported-technologies).

SQL Server permanece o único provider Web, via `Microsoft.Data.SqlClient` e SQL explícito. O projecto Web não usa EF Core. O painel oferece MSSQL no Free até 1 GB e sem backup automático diário; o proprietário limitou este plano a pré-produção sintética, sem uso comercial ou dados pessoais de produção. O PostgreSQL aparece na lista genérica de tecnologias suportadas, mas não é anunciado como base incluída no Free; não foi adicionado.

O servidor suporta IIS/ASP.NET Core sem Docker. O publish é framework-dependent para .NET 10, compatível com o runtime anunciado pelo host. O Free não oferece domínio próprio; usa subdomínio MonsterASP. Premium Single acrescenta domínio próprio, HTTPS/backup diário conforme a oferta atual e mais memória/base; a migração conserva o mesmo desenho e exige revalidar perfil IIS, armazenamento, certificados, limites e backups. [Comparação de planos](https://www.monsterasp.net/Pricing/).

## Segurança, chaves e bloqueio operacional

- `Program.cs` fixa `ApplicationName` Data Protection em `PocketVault.Web` e mantém os defaults do ASP.NET Core/IIS. Não foi configurado caminho efémero nem uma pasta customizada. A documentação Microsoft alerta que escolher um repositório explícito pode alterar/desligar a proteção automática de chaves em repouso; confirmar o comportamento efetivo no painel. [Predefinições de key management](https://learn.microsoft.com/aspnet/core/security/data-protection/configuration/default-settings), [cifragem de chaves em repouso](https://learn.microsoft.com/aspnet/core/security/data-protection/implementation/key-encryption-at-rest).
- O teste local recria um provider Data Protection com chave temporária e valida descodificação depois da recriação do provider. Isto não é um restart do worker IIS MonsterASP. Ainda têm de ser verificados no painel a persistência e ACL efetivas, e continuidade após reciclagem/redeploy.
- A aplicação lê `ConnectionStrings__PocketVaultAuth` e opções de deployment de variáveis/configuração ASP.NET Core no painel. Configurar `PocketVault__Auth__OwnerBootstrapCode` e `PocketVault__Auth__OwnerBootstrapCodeExpiresUtc` fora do repositório; o prazo deve estar no futuro, ser UTC round-trip e expirar rapidamente. Remover ambos depois do primeiro Owner. `--migrate-schema` usa uma ligação separada configurada só para essa operação. Nenhum endpoint ou provisionador remoto é adicionado. Não foi possível verificar os nomes/limites efetivos no painel nem testar a conectividade SQL; esses gates mantêm-se.
- Novos segredos TOTP de conta usam Data Protection v2. Segredos antigos sem o marcador continuam a depender de compatibilidade DPAPI para descodificação e devem ser substituídos por reinscrição de TOTP. Esta transição precisa de ensaio em conta sintética antes de migrar qualquer conta existente.
- O processo usa apenas SQL Server e configuração de deployment fora dos ficheiros publicados. A publicação não executa `--migrate-schema`; Production valida schema/readiness no arranque e fecha se a configuração/ligação não passar. O proprietário deve preparar um banco sintético vazio e um plano de backup/restauro aprovado antes de qualquer DDL.
- Por omissão, Production recusa uma identidade SQL com privilégios de alteração de schema. Se o painel MonsterASP não permitir remover esses privilégios da identidade Read+Write, pode ativar-se PocketVault__SqlServer__AllowSchemaModificationPrivileges=true. Isto ignora apenas a recusa por privilégios; mantém a validação do schema/histórico e não executa DDL. A aplicação regista um aviso de risco no arranque. A identidade SQL continua capaz de alterar tabelas.

- Por omissão, Production recusa uma identidade SQL com privilégios de alteração de schema. Se o painel MonsterASP não permitir remover esses privilégios da identidade `Read+Write`, pode ativar-se a exceção explícita `PocketVault__SqlServer__AllowSchemaModificationPrivileges=true`. Isto ignora apenas a recusa por privilégios; não ignora validação de schema/histórico nem executa DDL. A aplicação regista um aviso de risco no arranque. A identidade SQL continua capaz de alterar tabelas; manter a opção desligada se o host permitir uma conta com privilégios menores.
- Escritas do cofre, compra, cobrança e download público continuam desligados. Não transferir conta, cofre, ciphertext de cliente, identificadores ou dados pessoais para Free.
- O `appsettings.json` publicado não tem connection string. `appsettings.Development.json` e perfis `Properties/PublishProfiles` ficam excluídos. `.gitignore` agora ignora os perfis locais. O pacote é verificado por nomes de ficheiro, JSON de configuração e manifesto.

## Publish, ZIP e integridade

Gerar um pacote novo com PowerShell 7 a partir da raiz:

```powershell
pwsh -NoProfile -File scripts/publish-monsterasp-free.ps1
```

O script executa `dotnet restore PocketVault.slnx -m:1` e `dotnet publish src/PocketVault.Web/PocketVault.Web.csproj --configuration Release --no-restore -m:1`, gera `web.config` através do Web SDK/IIS Hosting Bundle, valida os ficheiros necessários, exclui as settings Development, cria `manifest.json` com SHA-256 por ficheiro e gera o ZIP mais o sidecar SHA-256. Escolhe uma nova pasta de saída e recusa sobrescrever artefactos. Não contém operação de deployment.

Verificar um artefacto:

```powershell
pwsh -NoProfile -File scripts/tests/monsterasp-package.tests.ps1 -PackagePath <caminho-do-zip>
pwsh -NoProfile -File scripts/measure-web-memory.ps1 -PackagePath <caminho-do-zip>
```

O segundo comando valida o hash, extrai o ZIP para `%TEMP%`, inicia a aplicação em loopback com `APPDATA`/`LOCALAPPDATA` isolados e sem User Secrets nem ligação SQL, verifica rotas/CSP e amostra private bytes/working set. Mata o processo e remove só a pasta temporária que criou. O relatório JSON fica junto do ZIP.

Artefacto local desta fase:

- ZIP: `artifacts/monsterasp-free-preproduction-20261021-180104/PocketVault-MonsterASP-Free-preproduction.zip`
- SHA-256 do ZIP: `40d61833e974656ff6b7665395b5a73f595cae5a9c6f6802077633cc6cd8f610`
- Manifesto interno: `manifest.json`; inclui revisão `0bfb9ed` e identifica `SourceWorkingTreeDirty: true`.
- Relatório local: `artifacts/monsterasp-free-preproduction-20261021-180104/local-smoke-memory-report.json`.

Este ZIP é uma compilação local de pré-produção, não uma release assinada nem uma publicação aprovada. Foi criado com checkout sujo e contém as alterações de trabalho presentes nesse momento. Só deve ser usado para validação local/revisão. Antes de qualquer upload futuro, criar uma versão limpa, rever o diff, gerar de novo, verificar o hash e obter autorização de publicação.

## Medição local de memória

Windows 10.0.26300, runtime .NET 10.0.11, pacote extraído localmente, 30 segundos e 59 amostras. A carga repetiu pedidos `GET /`, `/en/`, `/health/live` e `/health/ready` (quatro por ciclo), depois do arranque:

- Pico de `PrivateMemorySize64`: 42 582 016 bytes (aprox. 40,6 MiB).
- Pico de working set: 93 806 592 bytes (aprox. 89,5 MiB).
- Rotas e CSP: passaram.

É um baseline local do processo `dotnet`, sem IIS, ligação SQL, autenticação concorrente ou operações de vault/documentos. **Não comprova compatibilidade com 256 MB.** No host, abrir o painel Resource e medir pico de private bytes durante arranque, autenticação sintética e carga HTTP controlada. Se reinícios por memória ou pico acima de 256 MB forem observados, não publicar/usar Free; avaliar Premium ou otimização justificada por perfil.

## Procedimento de validação e rollback (apenas quando houver autorização separada)

1. Confirmar no painel que o website e a base SQL são Free, estão vazios, têm o limite atual esperado e aceitam a versão SQL suportada. Não copiar dados reais. Exportar a base sintética antes de cada mudança de schema; Free não tem backup automático diário.
2. Configurar a ligação runtime e os valores de deployment no painel/secret store do host; não usar `Development`, colocar segredos em ficheiros/artefactos ou executar migração no arranque. Só se o painel não permitir uma identidade SQL sem DDL, configurar `PocketVault__SqlServer__AllowSchemaModificationPrivileges=true` e aceitar que a identidade runtime pode alterar o schema.
3. Rever o ZIP, inventário/hash, configuração, `web.config`, CSP e dependências. Configurar `ASPNETCORE_ENVIRONMENT=Production`, `AllowedHosts`, IDs/origins WebAuthn e ligações exclusivamente no painel/secret store aprovado. Não executar migração via arranque.
4. Aplicar a migração SQL explícita apenas num schema sintético novo após confirmar que o provisionamento e backup/restauro funcionam. A versão Free continua sem dados pessoais de produção.
5. Transferir/extrair o conteúdo do ZIP para a raiz do website; `web.config` e `PocketVault.Web.dll` ficam na raiz e `wwwroot/` mantém-se junto deles. Validar `/health/live`, `/health/ready`, `/`, `/en/`, `/app`, `/vault`, `/login`, CSP, cookies e logs redigidos. Medir o pico no painel.
6. Para rollback de binários, guardar o ZIP anterior e repor exatamente os ficheiros anteriores, usando `app_offline.htm`/reinício da aplicação pelo painel. O rollback de schema exige restaurar o backup sintético; repor ficheiros não reverte DDL.
7. Em Premium Single, confirmar domínio, HTTPS, backups diários e limites no painel. Fazer backup/restauro ensaiado do SQL sintético, verificar transferência do key ring (DPAPI `LocalMachine` não é portável para outra máquina sem procedimento aprovado) e atualizar origem/canonical apenas numa nova compilação revista. Nenhuma migração, DNS ou publicação é executada por estes passos.

## Resultados anteriores à ADR-0056

Os resultados e o ZIP descritos nesta secção correspondem à revisão anterior e foram substituídos pela validação local acima. Mantêm-se como histórico, não como estado atual.

Resultados desta execução em 2026-10-21:

- `dotnet build PocketVault.slnx --configuration Release -m:1`: passou, 0 avisos e 0 erros.
- `dotnet test` focado nos testes `MarketingHostingTests`, `VaultLoginRedirectTests`, `DataProtectionRestartTests` e `HealthEndpointTests`: passou, 8/8.
- `node --test marketing/tests/*.test.cjs`: passou, 25/25.
- `scripts/tests/web-package-policy.tests.ps1`: passou.
- `scripts/tests/monsterasp-package.tests.ps1` sobre o ZIP final: passou; inventário e hashes do manifesto válidos.
- `scripts/measure-web-memory.ps1`: passou smoke local das rotas/CSP e medição por 30 s, 59 amostras.
- Uma execução filtrada de toda a solução ficou sem progresso e foi interrompida; não é aprovada nem contabilizada. A suite completa e os testes SQL não foram concluídos. Docker Desktop estava parado e a cobertura SQL atual usa SQL Server LocalDB; não foi contactada nenhuma base remota.

ZIP final local: `artifacts/monsterasp-free-preproduction-20261021-181129/PocketVault-MonsterASP-Free-preproduction.zip` (7 813 705 bytes), SHA-256 `7a14c47d43ec73d9dd704263d2c31d3ac5c048197b78b8ad3286614dde074e56`. O relatório associado aponta 43 069 440 bytes de private bytes e 96 354 304 bytes de working set no pico (30 s, 59 amostras). O ZIP foi gerado de uma árvore suja, com revisão-fonte `0bfb9ed`, e serve apenas para revisão/teste local. Qualquer alteração de código posterior requer nova compilação.

## Pendências atuais

Não foram executados testes com base de dados MonsterASP, migrações, deployment, HTTPS externo, reciclagem IIS, persistência do key ring no host, autenticação completa no browser nem medição de memória no painel. O smoke local e a suite sintética não aprovam o alojamento Free para dados reais ou produção. O pacote gerado tem checkout sujo e não deve ser publicado; a geração de pacote a partir de uma revisão limpa e aprovação explícita continuam necessárias.
