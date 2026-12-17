# Fase 5.1 — Hardening operacional de Auth/Email

**Data/estado:** 2026-11-06, alterações e validação locais concluídas na worktree `email-security-consolidation`. Sem commit, merge, rebase, push, publicação, migração operacional, configuração do MonsterASP ou envio SMTP.

## Resultado

Em Production, `PocketVault:DataProtection:KeysPath` é obrigatório. A configuração `../private/keys`, relativamente ao content root `wwwroot` documentado pelo MonsterASP, resolve para a pasta privada adjacente. O resolvedor rejeita diretórios dentro de `wwwroot` depois de normalizar a sintaxe Windows e consultar o destino físico dos componentes existentes por handle. Inclui traversal, namespaces estendidos/de dispositivo, alias com ponto final e junction/reparse point para a raiz pública.

O arranque cria apenas a pasta `keys` sob um diretório pai privado já existente. Enumera e lê as chaves XML e confirma criar, escrever, descarregar para disco, ler e apagar uma prova temporária. Depois do build do host, o mesmo provider `ApplicationName=PocketVault.Web` protege e desprotege um marcador aleatório; falha antes de SQL readiness e de começar a servir tráfego se algum passo falhar. A readiness existente continua a validar o schema SQL e os privilégios runtime.

O key ring continua restrito às finalidades internas da aplicação: Data Protection do framework, cookies, TOTP da conta e payloads da outbox. Não é usado por operações criptográficas do cofre. Não foi introduzida DPAPI: o provider indica que o XML persistido não fica cifrado automaticamente em repouso e recomenda a pasta privada/ACL no alojamento partilhado.

## SQL Server

`Program.cs` seleciona `ConnectionStrings:PocketVaultAuthMigration` apenas no comando explícito `--migrate-schema`; o processo normal compõe a aplicação com `ConnectionStrings:PocketVaultAuth`. Os testes usam identidade runtime separada e grants Auth/Email por tabela/coluna. Confirmam operações previstas, readiness com least privilege, ausência de `db_owner`, `db_ddladmin`, `db_datareader`, `db_datawriter`, `sysadmin`, `ALTER`, `CONTROL` e `CREATE TABLE`, e recusas de acesso administrativo/DDL.

A LocalDB foi criada com nome e GUID exclusivos. Antes do primeiro DDL, o script validou instância privada, versão SQL Server 17.0.4025.3, login/processo/proprietário iguais ao utilizador atual e apenas as quatro bases de sistema. As fixtures eliminaram as bases de teste; antes do encerramento, a instância voltou a conter apenas `master`, `model`, `msdb` e `tempdb`. Foi eliminada apenas essa instância; o manifesto de isolamento ficou preservado em `%TEMP%`.

## Validação

| Verificação | Resultado |
|---|---:|
| `dotnet restore PocketVault.slnx` | passou; dependências já restauradas |
| Build Release da solução, `-m:1` | passou; 0 avisos, 0 erros |
| UnitTests Release | 1 522/1 522 |
| `DataProtectionKeyRingTests` | 14/14 |
| `DataProtectionRestartTests` | 2/2 |
| `SqlServerRuntimeAuthEmailTests` | 4/4 |
| Readiness, migrations e grants (`SqlServerDisposableFixtureTests`, `SqlServerSchemaMigrationTests`, `SqlServerRuntimeCloudSyncTests`, `Phase5SchemaTests`) | 25/25 |
| `SqlServerMigrationCredentialTests` | 1/1; ligação runtime não permite executar `--migrate-schema` |
| Outbox, MailKit, Data Protection de homologação e headers/CSP (`Phase5EmailOutboxTests`, `MailKitEmailSenderTests`, `HomologationDataProtectionTests`, `SecurityHeadersTests`) | 40/40 |

Web Integration direcionada: **86/86**; os grupos acima não se sobrepõem.

As regressões confirmam que um ticket de cookie e um segredo TOTP v2 se descodificam depois de recriar o provider sobre o mesmo diretório de ficheiros, sem DPAPI. Uma mensagem sintética da outbox foi escrita no SQL pela identidade runtime e descodificada após criar um segundo provider. Também passaram os casos de pasta ausente, pai privado ausente, acesso negado a leitura/escrita, traversal, namespace Windows, alias com ponto final e junction normal/dangling.

`git diff --check` passou após a edição documental, sem erros de whitespace; o Git emitiu apenas avisos de normalização LF/CRLF em ficheiros alterados. Não foram executados testes de cliente, Desktop ou WebCryptoProof nesta fase porque o código dessas superfícies não foi alterado.

## ACL e limites operacionais

No MonsterASP, atribuir **Modify** apenas à identidade do application pool do website em `private/keys`, herdado pelo conteúdo. A identidade necessita de ler/listar XML existentes e criar, escrever e eliminar ficheiros; não necessita de `Full Control`. Não conceder ACL a `Everyone`, utilizadores anónimos ou outros sites. O armazenamento em ficheiro deixa o XML das chaves legível a qualquer principal com acesso ao diretório; a confidencialidade depende da ACL e do isolamento do host. Manter backup cifrado e controlado e restaurar as mesmas chaves antes do arranque.

O teste local prova I/O sob a identidade de teste e falha quando ACL local nega leitura ou escrita; não prova a ACL nem a persistência do application pool MonsterASP. A documentação oficial informa que a pasta privada fica fora de `wwwroot` e é mantida em deployment, mas faltam confirmação no painel, recycle/deployment, backup/restauro e identidade/ACL reais. A criação de um symlink NTFS não foi possível nesta sessão por ausência do privilégio Windows; junctions e tratamento de reparse points passaram.

## Recomendação

**NO-GO para o primeiro envio SMTP ou para ativar `DeliveryEnabled`.** Antes, fazer uma operação autorizada no MonsterASP para criar/verificar `private/keys`, aplicar ACL mínima, configurar `PocketVault__DataProtection__KeysPath=../private/keys`, reiniciar o site e comprovar que cookie/TOTP/outbox continuam utilizáveis. Só depois da persistência e restauro confirmados deve avançar o teste SMTP, com password separada e destinatário explicitamente autorizado. Esta fase não alterou o alojamento nem enviou mensagens.

Referências: [runbook MonsterASP](transactional-email-monsterasp.md), [ADR-0056](decisions/ADR-0056-web-hosting-auth-and-recovery.md), [ADR-0064](decisions/ADR-0064-account-recovery-and-vault-crypto-isolation.md), [documentação MonsterASP de Data Protection](https://help.monsterasp.net/websites/configuration/data-protection-keys), [Microsoft Data Protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-8.0).

## Seguimento — Fase 5.2 (2026-11-06)

A regressão de caminho revelou que a pasta podia ser substituída por uma junction pública entre a resolução inicial e a preparação do provider. A revalidação física foi acrescentada antes e depois da criação, e o provider recebe o caminho físico devolvido. Também foi acrescentado teste em processos distintos para persistência, key ring substituto vazio e restauro sintético. Resultados, limitações e procedimento de homologação estão em [relatório Fase 5.2](phase5-2-data-protection-homologation-2026-11-06.md).
