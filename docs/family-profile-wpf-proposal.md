# Proposta: Perfil, Família e integração Web/WPF

**Estado:** proposta técnica, sem aprovação de implementação · **Data:** 2026-10-26

## Objetivo e limites

Definir uma estrutura de titular da subscrição e membros associados, com identidade própria por pessoa, sem relações de parentesco e sem partilha de cofres nesta fase. Esta proposta não implementa API, schema, migrações, cobrança, uploads ou UI de Família.

## Estado confirmado no código

- A autenticação Web tem `AccountIdentity` e serviços de sessão, password, TOTP, passkeys e recuperação. `/account` gere MFA e sessões; não é ainda um perfil completo.
- O schema Web tem `accounts`, `vaults` e `vault_memberships`. A associação a um cofre é um contrato diferente da pertença a uma subscrição familiar; não deve ser reutilizada para conceder partilha.
- O catálogo comercial tem `FamilyCloudOffer`, com preços e contas incluídas, mas mantém a oferta indisponível. Não foi encontrada gestão de subscrições/pagamentos, de membros, endpoint de perfil/avatar ou métrica autoritativa de utilização por membro.
- O Web nega Cloud quando a fonte de entitlement não está operacional. A UI não deve inferir subscrição ou consumo a partir do catálogo.
- O WPF já tem `SecurityView`/`SecurityViewModel`, `AutoLockSettings`, `ISecuritySettingsStore` e `AutoLockController`. A preferência Web de tema é local ao browser. O Web não oferece atualmente uma preferência de bloqueio automático configurável.

## Modelo e contratos propostos

1. Uma entidade de subscrição familiar identifica um titular de conta e limites comerciais. Os membros são contas independentes ligadas a essa subscrição por um registo próprio de membership, com estados convite pendente, ativa e removida. A hierarquia expressa apenas responsabilidade pela subscrição, nunca parentesco.
2. A autorização deriva da sessão autenticada no servidor. Os endpoints não aceitam um `accountId` fornecido pelo cliente como autoridade. O titular pode gerir membros apenas dentro da família que possui e dos limites efetivamente concedidos pelo entitlement. Um membro só vê a sua própria identidade e dados autorizados.
3. Contratos HTTP candidatos, ainda sem esquema final: leitura do perfil próprio; leitura da família visível ao titular/membro; convite, revogação e remoção de membro, com antiforgery, rate limit, idempotência onde exista repetição e step-up/MFA em operações sensíveis. Definir DTOs sem credenciais, tokens, ciphertext ou conteúdo do cofre. Criar testes de autorização para titular, membro, conta não associada e sessão revogada antes de persistência.
4. A autorização familiar não cria `vault_memberships` nem concede leitura de envelopes, nomes de entradas, notas, documentos, chaves ou passwords. Partilha de cofre permanece um projeto separado, bloqueado por desenho criptográfico, ADR, formato/migração versionados, backup validado e testes de compatibilidade.
5. Métricas de espaço só são mostradas quando um serviço backend autoritativo conseguir calcular bytes e quota aplicáveis. Agregados familiares não incluem nomes de ficheiros ou dados de conteúdo. Métrica indisponível deve aparecer como indisponível; sem estimativas ou valores do catálogo.
6. Subscrição, estado, limites e renovação são fornecidos por uma fonte backend autoritativa. O catálogo de preços não concede direitos, e esta proposta não introduz Stripe, checkout ou alterações de plano.

## Perfil e fotografia

O perfil deve começar com os campos já disponíveis no servidor e estados explícitos para dados ainda não fornecidos. Não assumir nome/email de outra fonte nem expor contas por pesquisa pública.

O upload exige decisão própria sobre armazenamento privado e retenção. Antes de o aprovar: limites de bytes/píxeis, inspeção real do formato e descodificação/re-encode, remoção de metadados EXIF, nome aleatório no storage, autorização por conta, proteção contra conteúdo ativo, eliminação/substituição e backup/restauro. Não guardar avatar no IndexedDB do cofre nem servir upload como conteúdo executável. Até existir storage com ACL e ciclo de vida aprovados, usar iniciais; não criar botão de upload operacional.

## Configurações e comportamento entre clientes

- Web: a preferência atual de tema claro/escuro é local ao browser e não é dado de conta. O bloqueio Web continua com os limites definidos no cliente; não há seletor persistente nesta fase.
- WPF: bloqueio automático, bloquear ao minimizar, limpeza da área de transferência e preferências visuais continuam locais, através de `ISecuritySettingsStore`/`AutoLockSettings`.
- Conta: perfil, MFA da conta, sessões, subscrição e Família são estado de servidor e devem usar os mesmos contratos e políticas de autorização, quer chamados pela Web quer pelo WPF.
- WPF deve apresentar Perfil, Definições e Família em vistas nativas. Não reutilizar página por WebView e não implementar regras de autorização duplicadas no cliente. O Desktop continua utilizável offline; dados indisponíveis ficam identificados como não carregados, sem apagar estado local.
- Backups cifrados não são uma preferência nem um botão fictício; exportação/importação fica para a Etapa 3V, com autorização, desenho e validação próprios.

## Dependências antes da implementação

1. Decidir identidade de perfil e campos editáveis, incluindo verificação de alterações.
2. Aprovar modelo de convite, expiração, cancelamento, reenvio, remoção e efeito da mudança de titular.
3. Definir fonte de entitlement e reconciliação da subscrição sem depender do catálogo de preços.
4. Definir quotas e semântica de bytes; confirmar quais dados entram no consumo e como separar conteúdo cifrado, documentos e overhead.
5. Escolher storage privado do avatar e confirmar limites, ACL, retenção e restauro no host.
6. Rever ameaças de enumeração, CSRF, rate limiting, step-up, auditoria e isolamento multi-tenant; escrever testes negativos para cada rota.
7. Desenhar schema/migrações aditivas e rollback somente após os contratos e backup/restauro serem aprovados. Nenhuma migração foi executada nesta fase.
8. Definir contratos partilhados Web/WPF e comportamento offline, sem mover autenticação ou chaves do cofre para um serviço partilhado.

## Sequência recomendada

1. Completar Perfil de leitura e estado de subscrição usando dados autoritativos existentes; se faltarem, manter indisponível.
2. Definir contratos e autorização de Família, com testes de isolamento antes de migrations ou UI de mutação.
3. Implementar leitura da hierarquia e só depois convites/gestão, sob entitlement disponível e limites confirmados.
4. Resolver métricas de armazenamento com fonte backend e testes de privacidade.
5. Aprovar separadamente storage e processamento do avatar.
6. Integrar as vistas WPF nativas sobre os mesmos contratos de conta; manter as definições locais no store Desktop.
7. Tratar backup/recuperação na Etapa 3V e cofre partilhado num projeto criptográfico independente.

## Decisões que continuam abertas

- Campos editáveis do perfil e processo de verificação.
- Convites por email versus outro identificador, expiração e limites por plano.
- Definição exata de armazenamento medido e visibilidade por membro.
- Storage, formatos e limites do avatar.
- Política de saída/remoção do titular e continuidade da subscrição.
- Prioridade da implementação WPF relativamente às APIs de Família.

## Evidência consultada

`src/PocketVault.Web.Application/Auth/AccountCredentialContracts.cs`, `src/PocketVault.Web.Infrastructure/SqlServer/SqlServerAuthSchemaMigrator.cs`, `src/PocketVault.Web.Application/Commercial/CommercialCatalog.cs`, `CommercialCatalogSeed.cs`, `src/PocketVault.Web/Program.cs`, `src/PocketVault.App/Views/SecurityView.xaml`, `src/PocketVault.App/Presentation/SecurityViewModel.cs`, `src/PocketVault.Core/Security/AutoLockSettings.cs`, ADR-0040 e ADR-0046. A inspeção foi estática e read-only; não houve consulta a bases persistentes.

## Decisões do proprietário (2026-11-12)

Ver [ADR-0084](decisions/ADR-0084-perfil-familia-e-logos-dos-sites-2026-11-12.md): fotografia no servidor cifrada com sync, família só com subscrição e quota, perfil e família juntos como primeira fatia pós-RC, e logos dos sites descarregados por opção (desligada por omissão). Continua sem implementação.
