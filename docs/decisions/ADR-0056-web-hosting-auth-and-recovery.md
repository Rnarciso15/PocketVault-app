# ADR-0056 — Configuração Web, autenticação e recuperação em alojamento partilhado

> **Continuação comercial, 2026-10-24:** mantém-se a separação entre password da conta e password mestra. Foi confirmada como direção futura a verificação de email apenas para verificar/recuperar a identidade da conta; isso não repõe password do cofre, chaves nem material criptográfico. Nenhum fornecedor/canal foi escolhido ou integrado. Registo público continua fechado até essa capacidade, limites por origem/conta e demais gates serem aprovados. A implementação B1 de rights/quota e os respetivos limites estão em [relatório](../cloud-rights-quota-phase-b1-2026-10-24.md).

- **Estado:** aceite pelo proprietário em 2026-10-21
- **Substitui:** ADR-0032 para configuração de deployment; ADR-0055 apenas quanto à reutilização da password da conta para abrir o cofre.
- **Âmbito:** host ASP.NET Core Web, primeira conta Owner, segredos TOTP de conta e recuperação de conta/MFA.

## Contexto

O arranque em MonsterASP falhava porque exigia `RecoverySecrets` cifrados por DPAPI `LocalMachine`, ficheiro e ACL IIS provisionados por administrador. O plano partilhado não dá acesso administrativo ao servidor. A aplicação já usa configuração ASP.NET Core e SQL Server explícito. A decisão mais recente do proprietário exige passwords distintas para conta e cofre, mantendo a password mestra e os campos decifrados exclusivamente no cliente.

## Decisão

1. O host lê `ConnectionStrings:PocketVaultAuth` da configuração ASP.NET Core. Em MonsterASP, o operador configura variáveis por website como `ConnectionStrings__PocketVaultAuth`. A ligação de migração só é lida pelo comando explícito `--migrate-schema`; não é requisito para arranque normal. Nenhum segredo é incluído no código, `appsettings.json`, pacote ou logs.
2. A identidade SQL de runtime não executa DDL. Migrações continuam explícitas e usam ligação configurada separadamente. A aplicação não migra schema no arranque.
3. O primeiro Owner só inicia registo com um código aleatório temporário de 32 bytes, configurado em `PocketVault__Auth__OwnerBootstrapCode`, e uma expiração UTC em formato round-trip (`O`) configurada em `PocketVault__Auth__OwnerBootstrapCodeExpiresUtc`. A validação falha fechada se qualquer valor faltar, se o instante não for UTC ou se o prazo tiver terminado. O código é comparado em tempo constante e não é persistido; TOTP e transação serializável existentes completam o gate de uso único. Remover ambos após bootstrap. A aplicação arranca sem esses valores, mantendo registo fechado.
4. Password da conta e password mestra são distintas. A password da conta segue por HTTPS para autenticação e o servidor guarda apenas o hash. A password mestra é fornecida ao browser e nunca é enviada a endpoints de autenticação. Esta separação não é OPAQUE nem autenticação Zero-Knowledge.
5. Novos segredos TOTP de contas usam ASP.NET Core Data Protection, com marcador `PVTOTP2:` e finalidade estável `PocketVault.Web/AccountTotp/v2`. O host conserva `ApplicationName=PocketVault.Web` e os defaults IIS para persistência/proteção do key ring. Registos antigos sem marcador continuam a ser descodificados pelo adaptador DPAPI legado; migrar essas contas por reinscrição de TOTP. O TOTP administrativo local permanece separado e usa a proteção local já definida.
6. Códigos de recuperação de uso único dão acesso apenas à conta/MFA. O servidor conserva hashes SHA-256, nunca os códigos em claro. Após recuperar MFA, o utilizador pode revogar outras sessões e reinscrever TOTP. Não se repõe password de conta esquecida, não se altera ou abre o cofre, não se recupera a password mestra e não se lê conteúdo cifrado. A recuperação da password da conta requer um canal de verificação ainda não implementado.
7. Não introduzir EF Core, PostgreSQL, envio de SMS, serviços cloud de chaves nem endpoints de provisionamento. A integração de email não está implementada nem autorizada antes da avaliação e escolha explícita de fornecedor/canal.

## Emenda — alojamento partilhado com identidade SQL privilegiada

Em 2026-10-22 foi aprovada uma exceção operacional opt-in para hosts partilhados que atribuam permissões de schema à identidade SQL mesmo quando o painel apresenta a conta como `Read+Write`. A variável `PocketVault__SqlServer__AllowSchemaModificationPrivileges=true` ignora exclusivamente o gate que rejeita identidade SQL com permissões DDL em Production. O valor predefinido continua `false`; sem a variável, Production continua a falhar fechado nesse caso. O arranque continua a validar o histórico, tabelas e colunas requeridos e não executa migrações. Quando a exceção está ativa, é emitido um aviso sem dados sensíveis. A credencial de runtime conserva a capacidade de alterar o schema, pelo que esta opção reduz o isolamento e só deve ser ativada quando o host não permitir uma identidade menos privilegiada.

## Emenda — verificação e recuperação por email da conta — 2026-10-22

## Emenda — autenticação inicial de planos pagos — 2026-10-24

Por decisão do proprietário, Free continua utilizável sem conta. Lifetime Local, Pro Cloud e Family exigem conta PocketVault e autenticação online inicial para ativar/associar direitos. Isto não torna o desbloqueio do cofre dependente da Internet: Lifetime mantém PVLL/v1 e validação local permanente após ativação; Pro Cloud usa PVCE/v1 por até sete dias da última validação positiva, limitado ao período pago. A autenticação numa conta Cloud num dispositivo novo permite recuperar ciphertext para armazenamento local; password mestra, chaves privadas e plaintext nunca são enviados ao servidor. Esta política não declara os fluxos implementados; ver [ADR-0061](ADR-0061-autenticacao-inicial-e-associacao-dos-planos-pagos.md).


O proprietário aprovou email verificado como direção futura para confirmar o contacto e recuperar a conta esquecida. Isto permite planear uma integração de email depois de avaliar e escolher fornecedor/canal, privacidade, limites e operação. Não autoriza instalar dependências, configurar envios ou abrir registo público nesta fase. Email serve apenas a identidade da conta: não recupera password principal, chaves, MFA do cofre ou conteúdo cifrado. TOTP/MFA permanece e os gates da ADR-0040 para registo público continuam ativos.

## Emenda — alojamento partilhado com identidade SQL privilegiada

Em 2026-10-22 foi aprovada uma exceção operacional opt-in para hosts partilhados que atribuam permissões de schema à identidade SQL mesmo quando o painel apresenta a conta como Read+Write. A variável PocketVault__SqlServer__AllowSchemaModificationPrivileges=true ignora exclusivamente o gate que rejeita identidade SQL com permissões DDL em Production. O valor predefinido continua alse; sem a variável, Production continua a falhar fechado nesse caso. O arranque continua a validar o histórico, tabelas e colunas requeridos e não executa migrações. Quando a exceção está ativa, é emitido um aviso sem dados sensíveis. A credencial de runtime conserva a capacidade de alterar o schema, pelo que esta opção reduz o isolamento e só deve ser ativada quando o host não permitir uma identidade menos privilegiada.

## Consequências e limites

- A dependência da aplicação em `RecoverySecrets`, DPAPI `LocalMachine` e provisionador IIS é removida. A ADR-0032 fica histórica.
- A proteção contra leitura/alteração da base depende também da confidencialidade e integridade do key ring Data Protection do host. Não configurar key ring em armazenamento efémero ou pasta do publish. A persistência entre recycle/redeploy e disponibilidade multi-instância têm de ser verificadas no painel MonsterASP; não foram verificadas pelo processo local.
- Antes de publicar os novos binários, aplicar a migração explícita `20261021_account_recovery_codes` com a ligação de migração; o arranque recusa um histórico/schema incompatível e nunca executa DDL automaticamente.
- Contas TOTP antigas podem depender da máquina que as cifrou. A compatibilidade DPAPI só funciona se a antiga aplicação puder descodificar o registo no mesmo contexto Windows. Se o segredo não puder ser descodificado, a conta necessita de uma operação de recuperação MFA previamente aprovada; reinscrever TOTP substitui o formato antigo por v2. Não importar ciphertext DPAPI de uma máquina para outra.
- Códigos de recuperação substituem o fator TOTP perdido, não são um mecanismo para recuperar a password Identity perdida. Sem email ou canal equivalente, o operador não consegue recuperação self-service da conta esquecida.
- O plano Free é pré-produção sintética; limites, backups, termos e desempenho têm de ser confirmados no painel. Não usar dados pessoais de produção sem serviço e política de backup/restauro aprovados.

## Verificação

Testes usam apenas valores e contas sintéticos. A validação local não prova persistência do key ring nem limites no host MonsterASP. Consultar `docs/web-auth-deployment.md`, `docs/monsterasp-free-preproduction.md` e `docs/current-status.md` para estado atualizado. Nenhuma migração remota, publicação, DNS ou deployment é autorizada por esta ADR.

## Emenda — email transacional e key ring persistente — 2026-11-05

Esta emenda substitui os trechos anteriores que davam o envio de email como não implementado e presumiam os defaults IIS para persistência do key ring. A composição atual usa `PocketVault:Email`, MailKit e uma outbox SQL protegida por ASP.NET Core Data Protection. A entrega fica desativada por omissão; o worker não reclama mensagens para SMTP até `PocketVault:Email:DeliveryEnabled` ser explicitamente ativado. O SMTP MonsterASP é fixo a `mail2516.mailasp.net:587` com STARTTLS obrigatório e validação normal do certificado. O remetente é `notifications@pocketvault.pt`; o Reply-To pode ser `support@pocketvault.pt`.

Em Production, a aplicação falha fechada quando `PocketVault:DataProtection:KeysPath` falta ou resolve para dentro de `wwwroot`. Para MonsterASP foi preparado `../private/keys`, relativo ao content root. Esta configuração ainda não foi introduzida no painel; a ACL, persistência após recycle/deployment e o restauro da pasta têm de ser confirmados operacionalmente antes de ativar envios. A persistência explícita em ficheiro não cifra automaticamente os XML do key ring; restringir a ACL à identidade do site e manter backup independente controlado.

As migrações SQL continuam canónicas 1–19 e explícitas; a identidade runtime mantém grants mínimos, sem DDL. A outbox conserva payloads protegidos, claim atómico compatível com RCSI, idempotência, limpeza segura e classificação terminal de entrega SMTP ambígua. Não houve migration operacional, alteração no MonsterASP, DNS, password, secret ou envio real. Procedimento e valores preparados: [email transacional e Data Protection no MonsterASP](../transactional-email-monsterasp.md).

## Emenda — recuperação de conta sem recuperação do cofre — 2026-11-05

Pela [ADR-0064](ADR-0064-account-recovery-and-vault-crypto-isolation.md), autenticação/recovery da conta só controla identidade e transporte de ciphertext. O serviço de reset de password de conta exige prova duradoura atual do email e altera o hash Identity/revoga acessos; não altera cabeçalho nem envelopes do cofre. Ainda não há rota/UI pública para esse serviço. As finalidades atuais do key ring Data Protection permanecem internas ao host e não incluem chaves/conteúdo do cofre.

Limite a resolver antes de anunciar uma garantia absoluta: o endpoint de atualização de conta legada transmite a nova password de conta sem comparar localmente com a password principal. Se o utilizador reutilizar exatamente o mesmo texto, Identity recebe esse valor como password de conta. A política não torna o reset de conta dependente do cofre e não autoriza mudança do formato existente.

## Emenda — prontidão operacional do key ring — 2026-11-06

Em Production, `PocketVault:DataProtection:KeysPath` continua a apontar para `../private/keys`, relativamente ao content root `wwwroot` do MonsterASP. O arranque recusa caminhos públicos após resolução dos componentes físicos no Windows, cria a folha `keys` apenas se o pai privado existir, verifica acesso a XML e faz uma prova temporária de leitura/escrita/apagamento. Antes de readiness SQL ou tráfego, o provider protege e desprotege um marcador aleatório. Falhas interrompem o arranque. `ApplicationName=PocketVault.Web` mantém os propósitos existentes de cookies, TOTP de conta e outbox.

O armazenamento em ficheiro não cifra automaticamente os XML em repouso. Não se acrescenta DPAPI: no MonsterASP a fronteira é a ACL privada da identidade do site e o isolamento do diretório. Localmente foram testados restart lógico do provider, cookie, TOTP e outbox, resolução de junction/alias e ACL negada; a ACL real, recycle/deployment e restauro no MonsterASP continuam por provar. Ver [relatório Fase 5.1](../phase5-1-auth-email-hardening-2026-11-06.md) e [runbook](../transactional-email-monsterasp.md).

## Emenda — revalidação pós-criação do caminho — 2026-11-06

Uma regressão demonstrou que `keys` podia ser substituída por uma junction para `wwwroot` entre a resolução e a configuração do provider. `EnsurePersistentDirectory` volta a validar o destino físico antes e depois de criar a pasta e entrega ao provider o caminho canónico revalidado. O ACL continua a ser a defesa contra alterações concorrentes posteriores; a validação por caminho não elimina uma corrida contra outro principal com escrita. A prova local cobre processos independentes, substituição por key ring vazio e backup/restauro sintético. Identidade, ACL, recycle/deployment e restauro reais no MonsterASP continuam por verificar. Ver [relatório Fase 5.2](../phase5-2-data-protection-homologation-2026-11-06.md).
