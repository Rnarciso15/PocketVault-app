# Provisionamento e recuperação administrativa

Fase 2D: operação explícita do operador, exclusivamente numa consola Windows privada. Nenhum endpoint cria administradores; não há contas, passwords ou permissões predefinidas. Membership do cofre e direitos Free/Lifetime/Cloud não concedem administração.

## Preparação

1. Confirmar autorização operacional e identidade do operador, ambiente e alvo SQL. Nunca usar dados reais nos testes.
2. Aplicar a migração `20261011_admin_identity` pelo comando de migração existente, após backup/restauro e gates documentados para Production. O comando administrativo **não executa DDL**. Nesta fase só foram autorizadas bases descartáveis.
3. Configurar a ligação explícita de operador `ConnectionStrings:PocketVaultAuthMigration` num mecanismo de segredos do host apenas para a operação `--migrate-schema`. O arranque normal usa `ConnectionStrings:PocketVaultAuth`; não carrega `RecoverySecrets`. Não usar argumentos, ficheiros versionados ou exemplos com segredos reais.
4. A conta runtime não deve poder provisionar/alterar fatores ou permissões diretamente. O operador é uma autoridade do sistema operativo/base, independente das sessões de clientes. Restringir acesso às credenciais de operação e DPAPI por ACL e procedimento operacional.
5. Sem gravação de terminal, transcrição PowerShell, redirecionamento ou sessão partilhada. Segredo TOTP é apresentado **uma vez** para registar no autenticador. Password e código são introduzidos sem eco. O programa recusa consola redirecionada.

## Comandos disponíveis

Executar o binário Web preparado, numa consola Windows privada, com **um único argumento**:

```powershell
dotnet PocketVault.Web.dll --admin-provision
dotnet PocketVault.Web.dll --admin-reset-factors
dotnet PocketVault.Web.dll --admin-revoke-sessions
```

O programa não inicia o servidor HTTP nesse modo. Exige confirmação `CONFIRMAR`, login ou ID interno, motivo sem segredos e identidade Windows do operador. Provisionamento exige permissões nomeadas explicitamente, por exemplo `AdminRead,CommercialDraftEdit`; não existe «all» implícito. Password tem 16–128 caracteres. TOTP: segredo aleatório de 24 bytes, SHA1, seis dígitos e período de 30 segundos. Confirmar o código antes de persistir; o passo confirmado fica consumido, pelo que o primeiro login aguarda o código seguinte.

Permissões: `AdminRead`, `CommercialDraftEdit`, `CommercialPublish`, `CustomerSupportRead`, `CustomerSupportOperate`, `AuditRead`. Permissões de suporte são reservadas: não há endpoints de gestão de clientes nesta fase.

## Recuperação e revogação

Confirmar a identidade humana e autorização do operador fora da aplicação. `--admin-reset-factors` substitui **password e segredo TOTP**, confirma o novo autenticador e revoga todas as sessões numa transação auditada. Preserva ID e permissões. Não recupera por email, código público, primeiro cliente ou bypass MFA.

`--admin-revoke-sessions` revoga todas as sessões do ID indicado; novas sessões exigem novamente os dois fatores. Logout HTTP revoga apenas a sessão atual. Alterações futuras de permissões exigem um procedimento de operador/backend autorizado; não existe editor HTTP nesta fase.

A auditoria operacional guarda hashes de identidade Windows e motivo, eventos, ID administrativo e UTC/correlação; não guarda fatores. Conservar a correspondência e aprovação do operador no processo operacional apropriado. Uma falha de auditoria aborta provisionamento/recuperação.

## Limitações operacionais

DPAPI LocalMachine protege TOTP em repouso, reutilizando o adaptador existente. Exige Windows e política de backup/restauro do host; migração para outro host e múltiplas instâncias com chaves diferentes precisam de adaptador/procedimento validado. Não protege contra quem controla a máquina. O comando foi compilado e os serviços testados com fatores sintéticos; nenhum administrador real foi criado e a experiência interativa não foi executada nesta entrega.

Retenção, SIEM/sink de logs, NTP, limites na borda e roles SQL com grants mínimos devem ser preparados antes de produção. Administradores da base conseguem remover triggers; histórico append-only não é prova criptográfica de inviolabilidade.
