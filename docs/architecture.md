# Arquitetura — entrada atual

> **Extensão local — direção de produto confirmada, 2026-10-22:** prever modo local ligado ao Desktop para Free/Lifetime, independente da Internet, e modo Cloud reservado a Pro ativo. O cliente atual continua a usar API alojada; a ponte local não existe. [Decisões e fronteiras](commercial-and-extension-decisions-2026-10-22.md). Transporte/IPC e protocolo exigem desenho/ADR/revisão próprios; Native Messaging não foi selecionado e a proibição de escritas no Registry mantém-se.

> **Persistência Web, 2026-10-19:** Desktop usa SQLite local; Web/Server usa exclusivamente SQL Server através de `Microsoft.Data.SqlClient`. O arranque valida o schema, e a migração é um comando explícito. O preflight é SQL Server-only. Não há importação de base legada nem operação de alojamento autorizada.




> **Provider Web — implementação local, 2026-10-18:** Web/Server usa `Microsoft.Data.SqlClient` e SQL Server; SQLite fica apenas na aplicação Desktop local. As stores Web, schema versionado, composição, testes sintéticos e pipeline local foram migrados no worktree `web-sqlserver-provider`. A base PostgreSQL existente e os ficheiros `.pvchunk` não foram migrados; cutover e MonsterASP continuam bloqueados até haver plano operacional, backup/restauro e estratégia para DPAPI/TOTP.

Produto: Desktop Windows com SQLite cifrado local e Web alojada em ASP.NET Core/SQL Server, conforme ADR-0052; apenas o Desktop usa SQLite. O provider Web SQL Server está implementado localmente, com testes sintéticos em LocalDB. A migração da base PostgreSQL anterior e dos ficheiros `.pvchunk`, o cutover e o alojamento MonsterASP.NET permanecem pendentes. A sincronização usa transporte HTTPS isolado em `PocketVault.Sync`, ligado pela raiz de composição/fábrica da App. Core, Application e Infrastructure mantêm regras, criptografia e persistência sem fazer HTTP. Web/API aplica autorização por conta e armazena envelopes cifrados. BrowserCore e extensão são clientes próprios preservados.

Outbox, CAS, idempotência, snapshots e resolução explícita de conflitos estão integrados. Testes sintéticos locais cobrem o ciclo HTTP, dois clientes e recuperação por snapshot paginado; não validam deployment real nem disponibilidade pública de sync. O destino de alojamento escolhido em 2026-10-17 é MonsterASP.NET + SQL Server; o provider atual permanece PostgreSQL. G4/VPN não são requisitos. [ADR-0046](decisions/ADR-0046-desktop-local-web-sincronizada-e-alojamento.md), [estado](estado-atual.md) e [invariantes](security-invariants.md) definem o contexto atual.

## Referência técnica preservada

Os detalhes abaixo incluem a evolução entre branches. As referências a PostgreSQL no runtime Web, Cloudflare/MonsterASP por escolher, cloud-first ou sync ausente são históricas e não substituem esta entrada nem ADR-0052. A versão anterior completa está no arquivo da consolidação.

> **Emenda de produto, 2026-10-10:** [ADR-0046](decisions/ADR-0046-desktop-local-web-sincronizada-e-alojamento.md) prevalece em alojamento e direção: Desktop local cifrado + Web sincronizada; Cloudflare/MonsterASP por escolher; G4/VPN não são requisitos. Preservam-se as invariantes técnicas e gates de segurança. Descrições anteriores de cloud-first ou host obrigatório são históricas.

# Architecture

## Arquitetura de produto atual — ADR-0037, ADR-0038 e ADR-0046

PocketVault inclui uma aplicação Desktop Windows instalada, com cofre cifrado local, e uma versão
Web alojada que será sincronizada com o Desktop. O Desktop continua utilizável sem rede. A escolha
entre Cloudflare e MonsterASP pertence ao proprietário; G4, Tailscale e VPN não são requisitos.
Sync está implementado e validado em testes HTTP locais com dados sintéticos, mas ainda não foi
validado num deployment real nem deve ser anunciado como serviço disponível.

Os dados persistentes do Desktop ficam sob `%LOCALAPPDATA%\PocketVault`, através de
`AppDataVaultPaths`, independentemente da pasta de instalação. Executar o binário a partir de USB
não torna o produto portátil: esse cenário não é suportado nem validado. A extensão Chromium é um
cliente separado, com Manifest V3 e acesso de leitura aprovado; não usa o Desktop como broker.
O resolver valida contenção lexical, mas ainda não rejeita reparse points em todos os antepassados; ver o risco aberto
em [current-status.md](current-status.md).

O Server armazena ciphertext e metadata necessária, nunca a password principal, MK, VEK utilizável
ou campos desencriptados. Os clientes fazem KDF, cifragem e decifragem localmente. Um compromisso do
host que entrega código Web pode atacar uma sessão futura; ver o [threat model](threat-model.md).

As secções seguintes descrevem sobretudo a implementação Windows autónoma existente. Não definem
o transporte nem o armazenamento de uma futura integração Windows/Server; essa fronteira tem de
ser desenhada antes de a integração ser implementada.

**Exceção estreita — distribuição Desktop (ADR-0057):** `PocketVault.Infrastructure.Updates` usa HTTPS
apenas para obter metadados públicos e o instalador. A chave pública de confiança é compilada no
cliente; o adaptador não é transporte de sync nem cliente do Server. A App limita o uso de rede à
fábrica aprovada de sync, enquanto Core e Application permanecem sem referências de rede.

## Decisions

**Current Windows implementation: .NET 10 + WPF.** WPF is Windows-native and supports the session, clipboard and operating-system integration required by Desktop. This describes the existing Windows client; it does not constrain future mobile or other-OS clients. Avalonia remains a separate future platform decision.
# Arquitetura

Última revisão: 2026-10-05. Esta arquitetura descreve o estado atual e a direção decidida no
[ADR-0037](decisions/ADR-0037-servidor-autoritativo-e-clientes-sincronizados.md). Quando diferem, a diferença é marcada
explicitamente; não se trata trabalho futuro como implementação existente.

## Visão geral

```text
PocketVault Web ------------------\
                                    >--- HTTPS --- PocketVault Server
PocketVault Desktop Windows ------/                    |
        +--- SQLite cifrado local                        +--- blocos cifrados de documentos
             (offline)
```

- `PocketVault.Core`: regras, modelos, contratos criptográficos, contratos de sessão e helpers puros, sem dependência de UI, SQLite ou plataforma. `Core/Import` contém o leitor RFC 4180 e o mapeamento de linhas; `WebsiteAddress` partilha a definição usada pela projeção e pela importação. Os helpers criptográficos puros incluem `CryptoEnvelopeCodec`, `MfaKeyDerivationService`, `PasswordGenerator` e `CryptoSizes`. Os caminhos persistentes usam `AppDataVaultPaths`.
- `PocketVault.Application`: the use cases — `VaultService`, `SessionVaultService`, `VaultNoteService`, `VaultDocumentService`, `VaultSecurityService`, `VaultSessionManager`, `AutoLockController`, `CsvVaultImporter`, the operation coordinator and the shutdown watchdog — and the ports they need beyond `Core`'s (`IDocumentExportWriter`, `IImportFileOpener`, `ILegacySecuritySettingsFile`, `ITemporaryOpenStore`, `IWindowsIntegration`, the restore coordinator interfaces). It depends only on `Core`; it has no SQLite, DPAPI, Win32, WPF or network code.
- `PocketVault.Infrastructure`: adaptadores de criptografia, SQLite (`SqliteVaultRepository` por agregado), backup/restauro, ficheiros de documentos, relógio, clipboard, DPAPI, integração Windows e armazenamento/licenciamento local.
- `PocketVault.App`: WPF views and view models, commands, navigation, Windows event adapters, and the composition root. `CompositionRoot` is the only place that builds `Infrastructure` types; the `ShellViewModel` receives a `ShellDependencies` record of ports.
- `PocketVault.Sync`: transporte HTTP isolado, ligado por ação explícita na raiz de composição. O protocolo envia e recebe ciphertext; casos de uso e domínio não fazem HTTP. A App referencia o projeto para compor o fluxo.

O Server autentica e autoriza pedidos, valida forma e limites e persiste ciphertext. Web e Desktop são clientes do mesmo
cofre sincronizado; o alojamento operacional ainda não foi escolhido.

## Camadas e dependências

O código criptográfico browser reside no pacote ESM local `PocketVault.BrowserCore`, consumido pelo
Web através de Vite: Argon2id/limites, PVHC/PVLT, unwrap, payloads/AAD/cifra de entradas, notas e
documentos, sessão de chaves e gerador. Não importa DOM, Chrome, UI, origem, conta, cookies nem
transporte. O adaptador Web fornece os bytes dos WASM nos caminhos públicos existentes e liga
visibilidade, atividade e `pagehide` à sessão; timers, gerações, deadlines, chaves não extraíveis e
limpeza owned ficam no core. HTTP, upload/download e o adaptador SHA-256 em fluxo continuam no
Web. `PocketVault.BrowserCore` é a fonte canónica da criptografia browser, usada pela Web e pela extensão. Os READMEs dos
pacotes documentam as costuras de composição e as provas Node protegem a fronteira.

Unit and integration test projects mirror security boundaries and end-to-end persistence behavior.
As dependências apontam para dentro, conforme ADR-0034.

### Persistência Web local (ADR-0057)

`/vault-local` compõe o mesmo BrowserCore com um adaptador IndexedDB isolado. Persiste apenas PVHC e
envelopes cifrados de entradas/notas, IDs opacos e revisões aleatórias; não usa APIs/SQL/Cloud,
documentos ou service worker. `/vault` mantém a composição remota e `/vault-demo` continua volátil.
O schema IndexedDB v1 não é a versão autenticada PVHC. Ver [ADR-0057](decisions/ADR-0057-persistencia-cifrada-local-no-browser.md).

### Desktop

- `PocketVault.Core`: modelos, contratos, formatos, regras puras e helpers criptográficos independentes de plataforma.
- `PocketVault.Application`: casos de uso do cofre, sessão, lock, importação, backups e portas de infraestrutura. Depende
  apenas de `Core`.
- `PocketVault.Infrastructure`: adaptadores de criptografia, SQLite, ficheiros, backups, DPAPI, clipboard, Windows e
  relógio.
- `PocketVault.App`: WPF, view models, navegação e composição manual em `CompositionRoot`.
- `PocketVault.Sync`: fronteira de rede opcional. Lê e valida páginas do change log, envia mutações cifradas com
  CAS/idempotência e transporta cabeçalhos/blocos de documentos opacos. `PocketVault.App` só o referencia na
  composição do ciclo explícito de sync; view models e casos de uso não fazem rede diretamente.

- `IVaultRepository`: transaction and persistence boundary; valuable for corruption and integration tests. `CreateEntriesAsync` is its bulk form: one connection, one transaction and one commit, so an import pays one flush per batch instead of one per row.
- `ICsvFilePicker`: operating-system boundary for choosing a file to import, alongside `IExternalUriLauncher`. The path it returns is an ephemeral read-only input rather than a persistent path (ADR-0008), and the interface exists because no test can drive an OS dialog.
- `IKeyDerivationService` and `ICryptoService`: narrow audited crypto boundaries with test vectors and failure injection.
- `IVaultSession`: owns decrypted key buffers and locked/unlocked state.
- `IClipboardService`: isolates Win32 sequence-number ownership and timeout behavior.
- `IBackupService`: coordinates consistent snapshots, validation, rotation, and restore.
- `IClock` and a cryptographic random source wrapper only where deterministic tests require them.
### Server e Web

- `PocketVault.Web.Application`: autenticação, TOTP, autorização, modelos da store cifrada e portas para persistência,
  cabeçalho, idempotência e documentos.
- `PocketVault.Web`: host ASP.NET Core, endpoints, middleware, Razor e cliente Vite/JavaScript.
- `Client/security`: fronteira browser-only para Argon2id, WebCrypto, envelopes, sessão e transportes de ciphertext.

fronteira guardam estas dependências.

## Clean Architecture e Clean Code pragmáticos

Clean Architecture no PocketVault é direção de dependências, não quantidade de projetos ou interfaces: regras e casos
de uso apontam para dentro; UI, rede, sistema operativo, criptografia e persistência são adaptadores externos; só a
raiz de composição conhece os dois lados. Um endpoint Web recebe, valida, delega e devolve um DTO; não contém lógica de
persistência. Um view model coordena a interface; não abre ligação à base nem implementa criptografia.

Clean Code significa nomes de domínio claros, métodos pequenos com uma responsabilidade coerente, validação junto da
fronteira e tratamento explícito de falhas, concorrência e cancelamento. Não significa fragmentar cada método, criar
camadas sem comportamento ou abstrair funções puras. Uma interface só é criada numa fronteira que varia ou precisa de
ser controlada/testada — persistência, segurança, SO, relógio, aleatoriedade ou transporte — e uma nova dependência ou
padrão precisa de resolver um problema observado e documentado.

Como regra de evolução, uma funcionalidade nova começa no caso de uso e no modelo que lhe pertencem; só depois ganha
adaptadores concretos nas fronteiras que realmente usa. Não se introduzem mediadores genéricos, serviços de fachada,
DTOs duplicados, mapeadores, repositórios genéricos ou camadas adicionais apenas para "parecer" Clean Architecture.
O teste deve provar a regra ou a fronteira relevante, não congelar a estrutura interna sem valor de segurança ou de
comportamento.

## Persistência Code First, sem abstração especulativa

O modelo, as portas de persistência e a sequência de migrações vivem no código versionado. Este é o sentido de
**Code First** no PocketVault: o esquema é criado e evolui a partir de código revisto, e não de alterações manuais à
porque os limites de ciphertext, as transações, o CAS e os índices precisam de ser fáceis de auditar.

`Core` e `Application` não conhecem o fornecedor de dados. Cada adaptador em `Infrastructure` detém o respetivo
mapeamento, SQL, transações, índices e migrações. Uma troca de base de dados não é uma alteração de configuração: pede
um adaptador para as portas existentes, migrações e testes específicos do fornecedor, validação de concorrência e um
ensaio de backup/restauro e migração de dados. Esta separação evita reescrever casos de uso, sem esconder diferenças
reais entre fornecedores através de repositórios ou `UnitOfWork` genéricos.

Não se adicionam interfaces, ORM, repositórios genéricos ou suporte multi-fornecedor enquanto não existir uma segunda
implementação concreta que os justifique. A [ADR-0046](decisions/ADR-0042-persistencia-code-first-e-portabilidade-de-base-de-dados.md)
define esta disciplina; formatos criptográficos e os respetivos requisitos de migração continuam independentes dela.

O auto-lock usa atividade da aplicação, timeout configurável, opção de minimizar e eventos de bloqueio de sessão Windows.
Não existe monitor de remoção de volume: o Desktop instalado usa persistência local em AppData, conforme ADR-0037. As
transições de lock são idempotentes e coordenadas por cancelamento.
Assim, Code First não promete que uma troca de base seja automática: preserva os casos de uso e os formatos ao isolar
o fornecedor, mas obriga a validar no novo adaptador as diferenças reais de transações, concorrência, índices,
backup/restauro e migração de dados.

## Fronteira criptográfica

### Desktop

Criar, desbloquear, mudar a password principal e bloquear seguem o ciclo documentado em `vault-format.md`. A password
principal deriva uma MK por Argon2id; a MK desembrulha a VEK; a VEK cifra os payloads por AES-256-GCM. Buffers owned são
zerados segundo as invariantes possíveis no runtime .NET.

Usar SQL explícito com `Microsoft.Data.Sqlite`, transações curtas, rollback journal e `synchronous=FULL`. WAL não é usado;
a decisão original tinha em conta o cenário portátil, entretanto retirado, e não foi reavaliada nesta auditoria. Manter
SQLite e caminhos temporários sob `%LOCALAPPDATA%\PocketVault`.

Backups contain encrypted database state only. Create a consistent same-directory temporary snapshot, flush, validate SQLite integrity and expected application metadata, then rename. Restore prepares a validated replacement adjacent to the live database and a validated pre-restore recovery snapshot before replacement. Backup mutations are globally serialized. Same-volume rename narrows the replacement window and is not claimed to be crash-atomic. Create a backup before every migration and after meaningful changes with debounce. Retain 10 recent, 5 daily, and 4 weekly snapshots.

O fluxo de backup/restauro não promete durabilidade além das garantias de flush e rename documentadas; a base ativa fica
no volume local do utilizador, não numa pen.

## Publicação Windows

O artefacto de publicação pode ser uma pasta `win-x64`, mas isso não é Portable Mode: o cofre e restantes dados
persistentes continuam em `%LOCALAPPDATA%\PocketVault`. O código do instalador MSI existe; o ciclo de instalação,
upgrade e desinstalação continua por validar numa VM Windows descartável.
## Publication
### Web

O browser valida o cabeçalho, executa Argon2id, desembrulha a VEK e cifra/decifra localmente. A VEK fica em `CryptoKey`
não extraível numa closure privada. Strings JavaScript, DOM e implementações internas de WebCrypto impedem garantias de
apagamento físico; a limpeza é best-effort.

O Server nunca deve receber password principal, MK, VEK ou campos desencriptados. Observa necessariamente conta,
`VaultId`, tipos/IDs opacos, revisões, tamanhos, cursores, tombstones e tráfego. Um servidor comprometido que controle o
JavaScript servido continua capaz de atacar a sessão Web; isto não é escondido pela expressão “zero-knowledge”.

## Estado autoritativo no Server

estado/cursor do cofre, change log, idempotência e estado dos conteúdos de documentos. Para uma instalação Desktop
guarda apenas o hash da credencial, ligado a `AccountId`, `VaultId` e `ClientId`; o bearer é devolvido uma vez. Os
blocos cifrados dos documentos ficam num caminho configurado fora da pasta do site.

The published folder holds only the program: `PocketVault.exe` and its dependencies. Runtime data (`data`, `backups`, `config`, `logs`, `tmp`) lives under `%LOCALAPPDATA%\PocketVault`, so replacing the program does not place vault data beside the executable. MSI source exists; installation/upgrade/uninstall in an isolated VM is still pending. Logging is off by default.

## PocketVault Creator (removed)

The Creator, a separate application that installed, updated and repaired a copy on a USB drive (ADR-0006, ADR-0009), was removed in ADR-0037 (Fase 1). The Desktop is installed on the computer instead. The ADRs about it stay as history with a note pointing here.
Para registos:

- `Revision` é aleatória e opaca, escolhida pelo cliente;
- update/delete são CAS sobre `expectedRevision`;
- uma mutação aceite avança `StoreVersion` e escreve o change log na mesma transação;
- delete cria tombstone sem envelope;
- idempotência permite repetir uma operação sem duplicar o efeito;
- conflitos devolvem `409` e não escrevem.

O Server não valida AEAD porque não possui a VEK. O modelo atual é honest-but-curious: conteúdo e binding de cada
envelope são autenticados, mas frescura, completude e tombstones não estão criptograficamente ancorados contra servidor
malicioso.

## Desktop offline e sincronização

O endereço do PocketVault Server configurado para uma instalação vive em `config/server.json`, abaixo de
`%LOCALAPPDATA%\PocketVault`; é configuração não secreta, não uma URL compilada nem uma dependência de G4. O
ficheiro contém estritamente `{"serverUri":"https://.../"}` e não aceita tokens, passwords, query, fragmento ou
userinfo. Em Production só HTTPS é válido. Uma exceção de HTTP existe apenas quando o construtor explícito do adaptador
a ativa para `localhost`/loopback nos testes ou desenvolvimento; não é uma definição distribuída nem remota.

## Server, Web e sync Desktop

O Server persiste cabeçalhos, registos cifrados, cursores, change log, idempotência e conteúdo cifrado de documentos em
chaves do cofre. O Desktop mantém SQLite local e executa sync por ação explícita através de `PocketVault.Sync`, sem
introduzir HTTP em Core, Application ou Infrastructure.

## Email transacional e chaves Web

O Web envia confirmações de email através de `PocketVault.Web.Infrastructure.Email`: MailKit liga ao SMTP MonsterASP por STARTTLS e os pedidos passam pela outbox SQL. O corpo persistido usa ASP.NET Core Data Protection; o key ring também serve cookies/antiforgery e segredos TOTP de conta, nunca chaves ou conteúdo do cofre. Existe um serviço interno para reset da password de conta, mas ainda não há rota ou interface pública; não anunciar recuperação self-service da password por email. Production exige key ring persistente fora de `wwwroot`; o procedimento de ACL, backup e configuração do host está em [transactional-email-monsterasp.md](transactional-email-monsterasp.md). A entrega SMTP permanece desativada por omissão. A fronteira da recuperação está definida na [ADR-0064](decisions/ADR-0064-account-recovery-and-vault-crypto-isolation.md).

## Armazenamento Web no Server



O Server persiste cabeçalhos, registos cifrados, cursores, change log, idempotência e conteúdo cifrado de documentos em
PostgreSQL e no caminho de documentos configurado fora do site. A autenticação de conta autoriza os pedidos; não fornece
chaves do cofre. O Desktop mantém SQLite local e executa sync por ação explícita através de `PocketVault.Sync`, sem
introduzir HTTP em Core, Application ou Infrastructure.

## Armazenamento Web no Server

**Revisto pelos ADR-0038 e ADR-0046:** o Desktop é o produto local e o Web é o companheiro sincronizado. O que segue descreve o armazém do Web. O ADR-0036 previa o Desktop como legado e o G4 como única cópia do cofre. O armazém é o Postgres do Web (`encrypted_vault_records`,
`vault_headers`, `document_contents`, `write_idempotency`), e o conteúdo dos documentos vive em disco, fora da pasta do site
(`Vault:DocumentsPath`, um ficheiro por bloco cifrado). As portas `IVaultHeaderStore`, `IIdempotencyStore` e
`IVaultDocumentContentStore` vivem em `Web.Application` e os adaptadores em `Web.Infrastructure/Vault`. As rotas de escrita
existem sempre e só se mapeiam onde se exercitam ou com `Vault:WritesEnabled`. A ordem das fases e as comportas estão no
ADR-0036 e em `docs/roadmap.md`.

**Estado do cliente Windows:** WPF usa SQLite local e `PocketVault.Sync` para ações explícitas de sync. A integração
mantém HTTP isolado na fronteira de composição. Testes sintéticos cobrem ciclos, reconexão, idempotência, dois clientes e
snapshot paginado com tail; host real, quotas agregadas e carga continuam por validar.

**Estado da Browser Extension:** o cliente Chromium Manifest V3 existe e acede diretamente à API, sem usar Windows/Desktop
como broker ou Native Messaging. O escopo aprovado é leitura; M3 e fluxos autenticados continuam gates de validação.
O `vault.db` local mantém as garantias existentes: SQL explícito, transações curtas, rollback journal e
`synchronous=FULL`. Uma alteração local não espera pela rede.

O fluxo de sync implementado é:

1. gravar atomicamente a alteração local e uma intenção durável de sync;
2. quando houver sessão/rede, enviar com CAS e idempotência;
3. ler o change log desde um cursor local;
4. obter e validar envelopes ativos ou aplicar tombstones;
5. preservar ambos os lados perante conflito;
6. avançar o cursor apenas depois da aplicação local durável.

O transporte de leitura e escrita já conhece os três tipos, e `SyncOutboxSender` consome a outbox durável sem repetir
chaves: recebe a identidade estável de cada operação, devolve conflito ao coordenador e só altera o estado local depois
da resposta validada. `SyncRemoteApplyService` aplica batches remotos coalescidos, cursor e tombstones sob o portão da
sessão, recusando sobrescrever intents pendentes. `SyncRemotePullService` lê cursor, página e aplica o batch sob o
mesmo portão; `SyncOutboxPushService` faz o mesmo para a outbox. `SessionSyncCredentialProvider` entrega a credencial privada apenas
durante uma sessão aberta e `SyncBearerHandler` fá-la bearer de um pedido, limpando os bytes ao terminar. A raiz de
composição cria o adaptador apenas para uma ação explícita de sincronização; a superfície entregue aos view models não
expõe `HttpClient`, pedidos nem respostas.
Antes de publicar um envelope de documento pendente, a `Application` decifra-o sob esse portão apenas para identificar
o `contentId`, autentica o `.pvdoc` local e confirma o conteúdo opaco no Server. Um conteúdo já committed é comparado
pelo cabeçalho cifrado e não é reenviado; conteúdos referidos por envelopes `Pending` ou `Conflict` ficam protegidos do
varrimento local. Assim, nenhum metadado de documento sai antes do conteúdo correspondente, sem fazer o adaptador de
rede conhecer plaintext, VEK ou o formato interno do documento.
No sentido inverso, antes de a transação SQLite aplicar uma página remota normal que contém um envelope de documento,
a `Application` abre-o sob o mesmo portão para obter os metadados e garante o conteúdo local: descarrega apenas a
moldura opaca para um temporário, autentica cabeçalho e blocos e só depois permite o avanço do cursor. Um conteúdo que
já exista também é lido e autenticado; portanto corrupção local não é confundida com uma página aplicada. A recuperação
por snapshot usa a mesma pré-condição antes da substituição transacional; quando a cauda repete um registo da vista,
prepara apenas o estado final, para não descarregar conteúdo histórico já substituído.
A migração local 3
já cria outbox, cursor e tombstones depois de um backup cifrado prévio; quando a
migração está ativa, cada CRUD individual e cada batch de entradas grava alteração e intenção na mesma transação, e o
desbloqueio normal garante a migração depois do backup. Fora da composição do ciclo explícito, `PocketVault.App` não
referencia `PocketVault.Sync`. A migração valida a forma das tabelas e não altera `schema_version`, porque esse
campo entra no AAD.

O kit de recuperação offline usa o schema de cabeçalho 4 do Desktop. A transação de ativação guarda descriptor cifrado e header após backup validado, preservando os envelopes de conteúdo. Cofres com tabelas locais de sync são recusados; a criação posterior dessas tabelas também é bloqueada enquanto o header for schema 4. A Web não implementa ainda o contrato de transporte e continua incompatível com este schema até revisão própria.

## Concorrência e conflitos

O exemplo conceptual `expectedVersion=7` usa no PocketVault uma `expectedRevision` aleatória. O servidor compara-a
atomicamente e gera ordem global com `StoreVersion`. Não há last-write-wins por timestamp. Editar/editar e editar/apagar
preservam as versões até decisão explícita do utilizador.

A autenticação e revogação de instalações usam credencial ligada a conta/cofre/cliente; cookie e bearer não se misturam.
A credencial fica no envelope privado cifrado pela VEK e só sai como lease efémero para o handler. O transporte básico
está integrado e coberto por testes sintéticos. Continuam em aberto retenção/acknowledgements de tombstones, mudança da
password principal com clientes offline, UX de conflitos e validação do deployment real.
Continuam em aberto: retenção/acknowledgements de tombstones, mudança da password principal com clientes offline e UX
de conflitos.

## Ciclo de vida Desktop

Lock cancela operações, limpa o clipboard ainda owned, separa view models desencriptados, zera buffers controlados,
liberta a sessão e volta ao ecrã de desbloqueio. O shutdown normal fecha admissão, cancela trabalho não crítico, drena
operações admitidas e só depois liberta a sessão. Não há gatilho de lock por remoção de disco (ADR-0037).

O adaptador de sync participa nestes limites. Uma resposta de rede tardia não pode publicar plaintext, reativar sessão ou
persistir material derivado da VEK depois de revogação.

## Backups e recuperação

Desktop mantém backups cifrados locais. Server requer snapshot consistente da base, blocos committed, configuração
recuperável e uma cópia cifrada independente fora do host. Um backup só é confiável depois de restaurado integralmente
num local limpo e verificado.

`Vault:WritesEnabled` permanece desligado por omissão em Production até existir essa evidência. Estado autoritativo não
significa cópia física única, e sync não substitui backup.

## Deployment e portabilidade

O Desktop publica-se como pasta Windows `win-x64` self-contained, sem trimming, ReadyToRun, NativeAOT ou single-file. A
instalação não é Portable Mode: os caminhos persistentes continuam em `%LOCALAPPDATA%\PocketVault`, sem dependência do
Registo da aplicação. O MSI existe em código, mas o ciclo completo requer validação numa VM descartável.

O host do Server está por escolher. Compatibilidade, operação, TLS, backups e restauro têm de ser validados no destino
selecionado antes de qualquer deployment; G4/Tailscale/VPN não são pressupostos do produto.

macOS/Linux Desktop são evolução futura. Evita-se acoplamento novo sem necessidade, mas WPF e integrações Windows não
são reescritos especulativamente no MVP.

## PocketVault Creator — histórico removido

O Creator verificava distribuições e instalava/atualizava/reparava uma cópia portátil. Foi removido pelo ADR-0037; o texto
acima é apenas histórico e não representa um componente atual.

## Licenciamento comercial — Fases 3A e 3B

Modelo/codec em Core/Licensing; portas e casos de uso em Application/Licensing; públicas/verificação/store em Infrastructure/Licensing. A Fase 3B aplica Lifetime Local validada às mutações Premium de notas/documentos, mantendo leitura/exportação e recusando sync Premium. O keyring de release continua vazio; não há emissão operacional nem autoridade de produção. [ADR-0051](decisions/ADR-0051-licenca-lifetime-local-assinada-offline.md) e [evidência 3B](licensing-phase3b-2026-10-15.md).
