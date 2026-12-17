# ADR-0062 — Assistente inicial WPF e ativação da conta no browser

**Estado:** decisão de produto aceite pelo proprietário; desenho técnico, integração e implementação pendentes.

**Data:** 2026-11-14.

**Relacionadas:** ADR-0037 (Desktop instalado), ADR-0046, ADR-0047, ADR-0051, ADR-0053, ADR-0057, ADR-0060 e [ADR-0061](ADR-0061-autenticacao-inicial-e-associacao-dos-planos-pagos.md).

## Contexto e origem

O proprietário definiu nesta conversa um assistente para a primeira utilização da aplicação WPF, através de escolhas explícitas sobre configuração rápida/completa, backups, segurança, conta e funcionamento offline. Pediu o registo em ADR e um prompt de passagem a outro chat; não pediu implementação nesta fase.

A referência à experiência da Epic Games descreve apenas o comportamento pretendido: abrir o browser, autenticar no site e continuar automaticamente no Desktop. Não é evidência de um protocolo nem escolha técnica de integração.

## Decisões aceites

### 1. Conta e primeira utilização

- Uma instalação nova exige conta PocketVault e autenticação online inicial para concluir a configuração e usar a aplicação, incluindo o plano Free e a utilização exclusivamente local.
- Depois da ativação inicial, o uso local permitido pelo plano não exige novo login online periódico. Operações da conta e restabelecimento do acesso Cloud podem exigir autenticação atualizada.
- Sem Internet ou se o login for cancelado, uma instalação ainda não ativada guarda apenas o progresso não sensível e não conclui a primeira utilização. Uma instalação já ativada continua com o uso local permitido pelo plano.
- Utilizadores que já possuem cofre numa versão anterior recebem um pedido de associação à conta, mas podem adiá-lo e continuar a aceder ao cofre. A revisão das restantes configurações também é opcional e preserva dados e escolhas existentes.
- Esta decisão substitui o ponto 1 da ADR-0061, que permitia começar a usar Free sem conta. Preserva as restantes regras de direitos, identidade, criptografia e compatibilidade dessa ADR. Não constitui autorização para bloquear retroativamente cofres existentes.

### 2. Login no browser e continuação no Desktop

- A WPF abre o browser para autenticação na conta Web PocketVault e retoma automaticamente quando a autenticação terminar com sucesso.
- A autenticação da conta não desbloqueia o cofre, não deriva as suas chaves e não concede direitos comerciais por si só.
- Se a conta já tiver um cofre Cloud e houver autorização para lhe aceder, a app pede confirmação para o ligar e solicita a password mestra para o desbloquear. Não substituir nem fundir silenciosamente um cofre local existente.
- O mecanismo de retorno, a prova de ativação e o armazenamento de credenciais exigem desenho e revisão próprios. Um redirect ou flag local não constitui prova de autenticação ou de entitlement. Não registar credenciais, passwords, chaves ou conteúdo sensível em URLs, logs ou estado do assistente.
- Preservar a proibição de escritas no Registry; não pressupor um esquema URI personalizado nem selecionar Native Messaging por analogia com outra aplicação.

### 3. Planos e extensão

- Free e Lifetime mantêm utilização e extensão locais; Pro Cloud/Família mantêm Web e sincronização segundo os respetivos direitos. Criar conta ou concluir o login não concede sync, Premium ou acesso entre membros da família.
- A ativação inicial não altera os formatos PVLL/PVCE nem os prazos dos direitos pagos. Uso local sem novo login não significa Premium Cloud permanente.
- **Pendente de escolha do proprietário:** se a extensão exige autenticação própria no browser ou se a associação segura ao Desktop ativado é suficiente no modo local. Não implementar uma opção como se estivesse aprovada. A extensão local continua a ter como objetivo funcionar sem Internet após configuração, respeitando sessão e bloqueio do Desktop.

### 4. Assistente rápido e completo

- O utilizador escolhe configuração rápida ou completa. Ambas incluem criação ou restauro do cofre e explicação curta dos limites da recuperação, com confirmação de leitura.
- A rápida apresenta valores recomendados de bloqueio automático e limpeza da área de transferência, permitindo ajustá-los; pede a pasta de backups, mas permite «Configurar mais tarde».
- A completa acrescenta configuração de segurança/backups, arranque com o Windows, comportamento no tabuleiro, importação de passwords e ligação à conta/extensão quando disponíveis. Importação e ligação à extensão podem ser adiadas. A ativação inicial da conta é obrigatória em ambos os percursos e substitui a escolha anterior de a adiar numa instalação nova.
- A ligação inicial da conta não deve ser repetida no percurso completo. Funcionalidades indisponíveis não são apresentadas como utilizáveis. O uso do assistente não autoriza modificar o Registry para implementar arranque automático.
- Ao interromper a configuração, retomar no último passo por concluir, persistindo apenas escolhas não sensíveis e pedindo desbloqueio quando necessário. A retoma deve reconhecer um cofre já criado sem o recriar nem sobrescrever.
- Login e unlock continuam fluxos distintos; o assistente não persiste a password mestra nem material de recuperação.

### 5. Backups

- Permitir escolher um destino para cópias de segurança cifradas, por exemplo disco externo ou pasta local gerida pelo OneDrive. Pode ser configurado mais tarde, incluindo no percurso rápido.
- Criar backups automaticamente após alterações, agrupando alterações próximas, e manter criação manual por botão.
- Se o destino estiver indisponível, permitir continuar a usar o cofre, mostrar backup pendente e voltar a tentar quando for possível. Não apresentar como concluído um backup cuja escrita não foi confirmada.
- Uma pasta OneDrive para backups não equivale ao sync PocketVault nem exige introduzir integração com a API OneDrive.
- O cofre e o estado interno permanecem em `AppDataVaultPaths`, sob `%LOCALAPPDATA%\PocketVault`. O pedido de destino externo refere-se às cópias, não à relocalização do cofre. A escrita automática externa precisa de desenho explícito e reconciliação com a invariante de caminhos antes de implementação; esta ADR não flexibiliza genericamente essa fronteira.
- Formato de backup, confidencialidade de metadados, atomicidade, conservação, intervalo de agrupamento, deteção de disponibilidade e restauro consistente de cofre/documentos continuam por desenhar ou confirmar na base escolhida. Não considerar um snapshot SQLite, por si só, prova de um contentor integralmente cifrado. Qualquer alteração de formato/criptografia mantém os gates de ADR técnico, backup, migração e compatibilidade.

### 6. Recuperação

- Explicar a diferença entre cópia de segurança e recuperação de password esquecida, com confirmação de leitura.
- Descrever apenas mecanismos realmente disponíveis e validados na versão. O login na conta não é apresentado como recuperação da password mestra; não prometer kit de recuperação por existir uma proposta.

## Alternativas discutidas

- Configuração toda obrigatória, apenas essencial ou rápida/completa: escolhida rápida/completa para guiar sem obrigar a preencher opções secundárias.
- Conta obrigatória apenas para Cloud, também para extensão ou para toda a primeira utilização: escolhida a última, com continuidade offline após ativação e transição adiável para cofres existentes.
- Backup manual, diário ou após alterações agrupadas: escolhida a última opção, mantendo botão manual e funcionamento local quando o destino falha.
- Recomeçar após interrupção, dispensar o assistente ou retomar: escolhida retoma sem persistência de segredos.

São alternativas de produto discutidas nesta conversa, não ensaios técnicos comparativos nem resultados de usabilidade.

## Propostas ainda não aprovadas em detalhe

A ordem exata dos ecrãs, resumo final de escolhas/pendências e apresentação «Entrar/Criar conta» no browser foram sugestões do assistente, sem seleção explícita posterior. O implementador pode apresentá-las no desenho; não as deve atribuir ao proprietário como decisões já confirmadas. Os valores numéricos de segurança/conservação e a semântica de terminar sessão, trocar conta, reinstalar ou perder a prova de ativação também não foram decididos.

## Próxima fase e critérios de validação

1. Escolher base Git atual e reconciliar apenas o necessário, preservando WIP/worktrees; verificar implementação existente de conta, licenciamento, sync, backup e extensão.
2. Elaborar desenho técnico/plano com fronteiras de confiança, associação conta/cofre, retorno autenticado ao Desktop, persistência de ativação/progresso, compatibilidade e escrita de backups externos. Obter revisão/aprovação conforme os gates do projeto antes de implementação dependente.
3. Resolver com o proprietário o login da extensão quando necessário para essa parte; manter o trabalho WPF e o da extensão separados.
4. Validar com dados sintéticos os percursos rápido/completo, criação/restauro, cancelamento/retoma, ativação e abertura offline, transição de cofre existente, falha/duplicação/expiração do retorno do browser, isolamento entre contas, destino de backup indisponível e restauro dos backups produzidos. Verificar UI WPF, acessibilidade, CSP nas superfícies browser e ausência de segredos em logs/artefactos.
5. Executar checks aplicáveis e suites .NET com MSBuild sequencial (`-m:1`); documentar resultados reais e limites, sem declarar E2E ou disponibilidade operacional por inferência.

## Evidência e limites desta fase

Em 2026-11-14 foram registadas decisões explícitas da conversa, consultados documentos canónicos e confirmado o checkout `ramo-interno` com WIP preexistente. Esta fase é documental: não implementa UI, autenticação, backups, extensão, licenciamento ou sync; não valida protocolo, segurança runtime ou produção. Não autoriza commit, push, deploy, instalação, cobrança, emissão real de licenças, migração de produção nem uso de dados reais.

Prompt de continuidade: [desenvolvimento do assistente](../prompts/2026-11-14-assistente-inicial-wpf.md).

## Adenda de integração — 2026-11-17

O PR #23 (`ramo-interno`, tip `c483fdc7`) trazia uma implementação alternativa deste ADR: o assistente `InitialSetup*` (rápida/completa, ativação de conta obrigatória antes de criar ou restaurar o cofre, retoma de progresso não sensível, convite de revisão para cofres existentes). Ao refazer o PR sobre o `master`, o proprietário decidiu que **prevalece a implementação do `master`**: o assistente curto de `077dd62d` (Seguinte/Anterior/Saltar) e a loja DPAPI da conta (`WindowsDpapiDesktopAccountCredentialStore`). O código `InitialSetup*` do PR **não** foi integrado e continua disponível no ramo do PR como referência.

Consequência a decidir pelo proprietário: o `master` **não** exige ativação online antes de criar ou restaurar o cofre (ponto 1 e 4 deste ADR e ponto 3 do ADR-0092 só estão cumpridos na parte da conta/Família já existente). Se se quiser o bloqueio por ativação, reaproveitar o `InitialSetupService` do PR sobre o assistente do `master` é uma tarefa própria. A fotografia de perfil ([ADR-0094](ADR-0094-fotografia-de-perfil-partilhada.md)), os backups externos v2 ([ADR-0093](ADR-0093-pvbak-full-v2-manifest-cifrado.md)), o agendador de backups e o atalho de arranque «Iniciar com o Windows» (sem Registry) do PR foram integrados e não dependem do assistente do PR.

## Adenda — ativação online obrigatória implementada (2026-11-17)

Estado: **aceite e implementado localmente** (sem push, deploy, migração ou dados reais). Decisões do proprietário de 2026-11-17, que concretizam o ponto 3 do [ADR-0092](ADR-0092-projeto-academico-sem-comercializacao-2026-11-17.md) sobre o assistente do `master` (a implementação `InitialSetup*` do PR #23 continua não integrada).

| # | Decisão | Implementação |
| --- | --- | --- |
| 1 | A app Desktop exige **ativação online com conta, também no plano grátis**. Sem Internet na primeira vez **bloqueia até ativar**; depois de ativada funciona offline. | `App.OnStartup` pede a ativação antes de compor o shell e de tocar na base do cofre; `ActivationWindow`/`ActivationViewModel` com estados a verificar, por ativar, a aguardar o browser, sem rede e erro. |
| 2 | Identificação = **email + password + MFA (TOTP) da conta Web**, sem autenticação paralela. | Reutiliza `DesktopAccountService`/`DesktopAccountGateway` (autorização no browser com PKCE, token de dispositivo em `desktop_account_devices`). A password e o código MFA são escritos **só no browser**; o Desktop nunca os vê, não tem campos para eles e nunca os regista. |
| 3 | Guardar a ativação com mecanismos já aceites. | `WindowsDpapiDesktopActivationStore`: `config/desktop-activation.bin` sob `AppDataVaultPaths`, DPAPI do utilizador atual (como a credencial da conta), só `AccountId`, `DeviceId` e duas datas. Sem Registry, sem criptografia nova, sem token. Ficheiro ilegível, adulterado ou de outro utilizador do Windows = não ativado. |
| 4 | Revalidação periódica sem bloquear o uso offline. | `DesktopActivationService.RevalidateAsync`: ao arrancar e de 6 em 6 horas (intervalo de validação de 24 h). Sem rede, servidor em baixo ou ligação expirada **nunca bloqueiam**; só uma recusa explícita (401/dispositivo revogado) ou uma conta diferente apaga a ativação, bloqueia o cofre e volta a pedir ativação. |
| 5 | Nunca enviar dados do cofre. | A ativação usa apenas os endpoints da conta (`/connect/desktop/*`, `/api/account/desktop/profile`); não passa pela sessão do cofre, pela password principal nem pela sincronização. |

Backend: nenhum endpoint novo. O único acréscimo é o limite `desktop-profile-reads` (30 pedidos/min por conta e origem) no `GET /api/account/desktop/profile`, que a revalidação usa e não tinha limite. Autorização continua a vir do token de dispositivo validado pelo servidor, nunca do cliente. **Sem migração** (o esquema `desktop_account_devices` não muda).

Limites e decisões que ficam ao proprietário:

- A ativação é uma regra de produto local, **não uma fronteira criptográfica**: não cifra o cofre, não deriva chaves e não concede direitos; quem controla a conta de utilizador do Windows pode apagar ou recriar o ficheiro. Não é DRM.
- Cofres já existentes sem ativação também ficam bloqueados até ativar (ponto 1 do ADR-0092), exceto se a conta já estava ligada e o servidor a confirma (adoção sem novo login). O ADR original proibia bloquear retroativamente; esta adenda é a decisão mais recente do proprietário e **pode ser relaxada** (por exemplo, adiável para cofres existentes) sem alterar o resto.
- Não existe URL de servidor por omissão (alojamento por decidir): se o endereço HTTPS não estiver guardado, o ecrã de ativação pede-o. Quando houver domínio definitivo, convém um valor por omissão na composição.
- Ligação expirada (token de 30 dias) apenas sugere renovar; o banner de renovação foi acrescentado em 2026-11-18 (adenda abaixo).
- Os scripts de UI automation e testes que abrem `PocketVault.App.exe` precisam de um perfil já ativado; não foi acrescentado nenhum interruptor de contorno.

## Adenda — decisões de 2026-11-18: bloqueio retroativo, revogação e banner de renovação

Estado: aceite e implementado localmente (sem push, sem migração, sem endpoint novo). Decisões do proprietário de 2026-11-18:

| # | Decisão | Implementação |
| --- | --- | --- |
| 1 | Cofres locais já existentes **ficam bloqueados até ativar** (mantém-se a adenda de 2026-11-17). | Sem alteração. |
| 2 | Revogação **explícita** do servidor com o cofre aberto bloqueia o cofre e volta a pedir ativação; falhas de rede **nunca** bloqueiam. | Lógica movida de `App` para `ActivationRevalidator` (testável): `Revoked` bloqueia o cofre, esconde a janela e mostra o ecrã de ativação (se o utilizador desistir, a aplicação sai); `Unreachable`, `RenewalSuggested` e `NotDue` não bloqueiam. Coberto por testes. |
| 3 | A ligação da conta (token de dispositivo, 30 dias) tem **banner de renovação**. | `DesktopActivationService.RenewalWarningWindow` (constante, 7 dias), `GetRenewalStatusAsync` (leitura local, sem rede, sem apagar nada) e `RenewAsync`; `ConnectionRenewalViewModel` e banner no shell. |

Comportamento do banner: aparece quando faltam 7 dias ou menos («expira dentro de N dias» / «nas próximas 24 horas»); depois de expirar mostra «A ligação à tua conta expirou.» e continua a abrir e usar o cofre offline até uma recusa explícita do servidor. «Renovar agora» reutiliza o fluxo «Ligar conta» (`DesktopAccountService.LinkAsync`, autorização no browser com PKCE): **email, password e MFA só no browser**, nenhuma autenticação paralela, nenhum campo de credenciais no Desktop. Só renova com a **mesma conta** da ativação; outra conta desfaz a ligação nova (`RevokeAsync`), retira a ativação e volta a pedir ativação. Sem rede não abre o browser e explica o que fazer; o botão tem estado ocupado, «Cancelar» e `AutomationProperties` (nome, `LiveSetting=Polite`); cores por tokens `Pv.*` (estilo `Pv.Notice`, aviso). Sem Registry, sem criptografia nova, o formato do ficheiro de ativação não muda, nada do cofre é enviado e nada é registado em log.

Limites: o banner só aparece com o cofre desbloqueado (vive no shell); a leitura do aviso corre ao arrancar, ao desbloquear e após cada revalidação (de 6 em 6 h), não minuto a minuto; não foi observado com a janela real nem com um servidor alojado.


## Adenda — recusa explícita só com 401 (2026-11-18, revisão final independente)

A revisão final apontou que `DesktopAccountGateway.MapResponseError` tratava 401, 403 e 400 como `AccountCredentialRejectedException`, o que apaga a credencial e a ativação e bloqueia o cofre na revalidação. Um WAF, captive portal, proxy ou rate limit pode devolver 403 ou 400 (muitas vezes com HTML), o que contradiz «só uma recusa explícita do servidor bloqueia».

**Decisão:** só **401** (token inválido ou revogado) conta como recusa explícita. 400, 403, 429, 5xx e qualquer outro estado são `AccountGatewayUnavailableException`: estado «offline/inalcançável», sem apagar credencial nem ativação e sem bloquear o cofre. Verificação no servidor: os 403 do próprio PocketVault (`AccountAuthenticationMiddleware` por falta de prova de e-mail ou onboarding por concluir, âmbito de escrita da fotografia, prova de e-mail nas extensões) não significam revogação e não têm corpo JSON inequívoco de revogação; por isso nenhum 403 é tratado como rejeição. Consequência conhecida: um 400 na troca do código de autorização durante «Ligar conta» passa a ser reportado como serviço indisponível (tenta-se de novo), sem efeito sobre dados.

**Testes:** `DesktopAccountGatewayTests` (401 rejeita; 403 com HTML, 400, 429, 500 e 502 são indisponibilidade) e `DesktopActivationServiceTests` (gateway real: só 401 revoga e limpa a ativação; 403, 400, 429 e 500 mantêm credencial e ativação). Os testes falham com o comportamento antigo (403 e 400 revogavam). Menor: o `catch` do `UnverifiedAccountCleanupService` regista agora o tipo da exceção (EventId 4553), nunca a mensagem nem ids (`UnverifiedAccountCleanupLoggingTests`).

## Adenda — registo de sincronização autorizado pela ligação da conta (2026-11-18)

Estado: **aceite e implementado localmente** (sem push, sem migration, nada executado em produção; dados sintéticos). Decisão do proprietário de 2026-11-18, que fecha o trabalho Desktop deixado pendente pela correção de segurança I1 ([ADR-0078](ADR-0078-controlo-de-abuso-do-beta-publico-2026-11-11.md), adenda de 2026-11-18): resolver o registo de sincronização usando a **ligação da conta do Desktop** (`DesktopAccountAuth`: PKCE, token de dispositivo de 30 dias, já usado na ativação obrigatória), **sem** pôr email nem password da conta num campo do Desktop.

**Problema.** A correção I1 passou a exigir `email` + `password` no `POST /api/auth/desktop/register`, mas o `SyncDesktopRegistrationClient` só enviava o TOTP; o registo de sincronização respondia 401. Reabrir o fluxo anónimo só-TOTP estava fora de questão (um TOTP isolado escolhia a conta pelo cofre inicial e bloqueava o titular).

**Desenho.**

| Pedido | Prova | Origem da prova |
| --- | --- | --- |
| `POST /api/auth/desktop/register` | `Authorization: Bearer <token de dispositivo>` | Ligação da conta já guardada no Desktop (DPAPI, `WindowsDpapiDesktopAccountCredentialStore`) |
| idem | `code` (TOTP da conta) | Escrito pelo utilizador; só neste pedido HTTPS |

1. **A conta e o dispositivo vêm sempre do token, no servidor.** O middleware resolve o bearer como token de dispositivo (`DesktopAccountBearerEndpoint`): exige token não revogado nem expirado, conta ativa, prova de email atual e, no caso das contas académicas, ativação concluída. Um bearer de sincronização, um cookie (sozinho ou misturado com bearer) ou a falta de credencial dão 401 sem tocar em nenhum contador. `email`, `password`, `accountId`, `accountDeviceId` ou qualquer outro campo no corpo são ignorados (o corpo só tem `vaultId`, `clientId`, `displayName` e `code`).
2. **O cofre tem de pertencer à conta do token, antes de qualquer TOTP** (`VaultAuthorizationService.RequiresOwnerAsync`): um cofre alheio não gasta falhas de TOTP da conta. Recusa neutra (a mesma de um código errado).
3. **O TOTP da mesma conta mantém-se como segundo fator**, atrás do `TotpOriginGuard` (origem + conta, limite 4 < 5 do contador da conta, 429 com `Retry-After`) e do limitador `auth` por origem. A anti-enumeração mantém-se: cofre alheio e código errado devolvem a mesma resposta, com o trabalho de um TOTP gasto nos dois casos.
4. **O cliente de sincronização fica ligado ao dispositivo do token** (`desktop_clients.account_device_id`, coluna e índices que já existiam): a mesma transação de emissão confirma que o dispositivo continua válido. Consequência útil: revogar a ligação (desligar a conta no Desktop, ou `DELETE /api/account/desktop/device`) revoga também os clientes de sincronização que esse dispositivo registou (comportamento que o armazém já tinha e que passa a ter efeito). Renovar a ligação (mesmo `deviceId`, novo token) **não** revoga os clientes já registados.
5. **Estados HTTP distintos para o Desktop:** 401 = a ligação à conta já não vale (token); 403 = código ou cofre recusados (sem dizer qual); 429 = origem bloqueada; 409 = limite de instalações; 201 = registado. O cliente continua a não ler corpos de erro.

**Porque o TOTP continua a ser pedido (justificação).** O token de dispositivo prova «esta instalação foi ligada pela conta X há menos de 30 dias, no browser, com email, password e TOTP», mas não prova a posse atual do segundo fator: vive num ficheiro DPAPI que qualquer processo do mesmo utilizador do Windows pode ler, o âmbito (`account.profile account.device`) foi consentido como «sem acesso a cofres, sincronização ou licenças», e o registo emite um bearer de 90 dias com **escrita** na réplica cifrada. Pedir o TOTP no momento mantém essa escalada atrás de algo que não está no computador. Não existe prova equivalente já implementada (um âmbito novo exigiria nova autorização de todos os dispositivos já ligados e um esquema novo, sem necessidade). O texto da página de consentimento foi ajustado para o dizer («por si só, esta credencial não dá acesso a cofres, sincronização ou licenças; ligar a sincronização continua a exigir o código do teu autenticador»).

**Desktop.** `SyncDesktopRegistrationClient` envia o bearer de dispositivo e o TOTP, sem email nem password; `DesktopSyncRegistrationService` lê a credencial local (`DesktopAccountService.GetCurrentCredentialAsync`: sem rede, apaga a expirada) e, se não existir, **não faz pedido de rede** (`SyncAccountLinkRequiredException`); se o servidor responder 401, volta a confirmar a ligação (o que retira a credencial local quando está revogada) e o shell atualiza o banner «Renovar agora». A UI de sincronização (Definições) deixa de falar em «código temporário» e passa a pedir «o código do teu autenticador»; cada estado tem mensagem própria em português de Portugal (ligação em falta, ligação recusada, código/cofre recusados, limite de instalações, demasiadas tentativas, falha de rede), sem «sync» e sem pedir email/password. Sem Registry, sem criptografia nova, sem segredos em logs (`DesktopSyncRegistrationRequest.ToString()` não imprime o código nem o token).

**Fluxo cofre local → Web ([ADR-0039](ADR-0039-sync-do-desktop-com-o-g4.md) e [ADR-0040](ADR-0040-multi-utilizador-e-servico-alojado.md)).** Nenhuma alteração ao formato do cofre, ao envelope da credencial de sincronização (continua dentro do cofre, depois do registo), ao outbox ou ao pull. A única mudança é o passo de registo: passa a exigir uma ligação de conta válida neste computador **antes** do TOTP. O percurso do utilizador fica «ativar (já feito) → Definições → escrever o código do autenticador → Ligar». Em instalações cuja ligação expirou (30 dias), é preciso renovar primeiro («Renovar agora»); as sincronizações já registadas continuam a funcionar (a credencial de sincronização é independente e dura 90 dias).

**Removido.** O modo `email` + `password` + TOTP no corpo (da correção I1) foi retirado da rota: nenhum cliente o usava e deixava uma superfície com verificação de password sobre uma rota de sincronização. O fluxo anónimo só-TOTP continua recusado (401).

**Testes (dados sintéticos, SQL descartável).** Web: `DesktopSyncRegistrationDeviceLinkHttpTests` (servidor Kestrel real: cofre alheio sem tocar no TOTP, conta só do token, token de outra conta, código em falta/errado, guarda por origem, 401 sem credencial/token desconhecido/misturado com cookie/revogado/sem prova de email, bearer de sincronização não vale, revogar a ligação revoga os clientes, âmbito de fotografia também serve, resposta sem eco do token), `DesktopRegistrationAccountSelectionTests` (serviço) e `CloudHomologationKestrelFixtureTests` (homologação ajustada: o pedido com ligação de dispositivo e TOTP regista; só-TOTP e email+password sem ligação continuam 401). Desktop: `SyncDesktopRegistrationClientTests`, `SyncRegistrationMessagesTests`, `VaultSyncCredentialStoreTests`. Ver DEV-2026-083.

**Limites.** O token de dispositivo e o TOTP não foram testados num Desktop real contra um servidor alojado com MFA real; o banner de renovação não foi observado em janela real. Os baldes por origem são em memória (uma instância). O `DELETE /api/account/desktop/device` passa a ter mais efeito (revoga a sincronização desse dispositivo): quem «desliga a conta» no Desktop tem de voltar a registar a sincronização. O Desktop não pede email nem password em lado nenhum.

## Adenda — revalidação sem exceções soltas, ativação perdida e registo a meio (2026-11-18, revisão .NET I6 e M4)

Estado: **aceite e implementado localmente** (sem push, sem migration, sem alteração ao servidor; dados sintéticos). Responde aos achados I6 e M4 da revisão .NET de 2026-11-18 e a duas decisões do proprietário.

**1. Exceções na revalidação (I6).** `ActivationRevalidator.RunAsync` só apanhava `IOException`/`UnauthorizedAccessException`/`InvalidOperationException`; qualquer outra exceção da revalidação (um `HttpRequestException` não mapeado, um `CryptographicException` do DPAPI, um tempo-limite de rede como `TaskCanceledException`) saía de um temporizador `async void` e derrubava a aplicação. Agora `RunAsync` e `HandleRevokedAsync` contêm **toda a exceção não fatal** (fatais: memória, pilha, violação de acesso), cada passo isolado: uma falha ao atualizar o banner não impede o bloqueio por recusa explícita e uma falha ao bloquear o cofre não impede de esconder a janela e pedir ativação. O log (`Trace`, só tipo da exceção, nunca mensagem, caminho ou identificador) existe só para diagnóstico. `App` deixa de ter `async void`/`_ =` sem tratamento nas ações de ativação (`HandleActivationLostAsync`, `RevalidateActivationAsync`). Falha inesperada **não bloqueia** o cofre: só bloqueiam a recusa explícita (401) e a ativação perdida abaixo.

**2. Ficheiro de ativação perdido (decisão do proprietário: sem tolerância offline).** Se a revalidação encontrar a ativação ausente (`NotActivated`: ficheiro `desktop-activation.bin` apagado, ilegível ou de outro utilizador do Windows) a meio da sessão, o revalidador faz uma segunda leitura (500 ms depois) e tenta **readotar** a ligação da conta, como no arranque (`IsActivatedAsync`: só passa se a conta continua ligada **e o servidor a confirma agora**). Se não passar — sem Internet, ou ligação revogada —, **bloqueia o cofre, esconde a janela e mostra o ecrã de ativação até reativar** (se o utilizador desistir, a aplicação sai). Sem rede não há qualquer tolerância: não se abre o cofre sem prova de ativação. O que fica explícito ao utilizador (`ActivationReason.Lost`/`Revoked` em `ActivationViewModel`): «A prova de ativação deste computador desapareceu ou ficou ilegível…», «Para ativar outra vez precisas de Internet» e **«O teu cofre não foi apagado e continua guardado neste computador, cifrado»**. Nada neste caminho apaga o cofre, a credencial da conta ou a configuração (coberto por teste: só `lock`, `hide`, ecrã de ativação, `show`/`exit`).

**3. Notas não guardadas ao bloquear.** Confirmado por leitura (`ShellViewModel.LockAsync` → `Notes.Clear()` limpa título, conteúdo e `_dirty`, e `Workspace.Clear()` o rascunho de entrada) e por teste novo (`NotesLifecycleConcurrencyTests.LockingForRevocationDiscardsAnUnsavedNote`): `HandleRevokedAsync` e a perda de ativação passam por `LockAsync`, que é o mesmo caminho do bloqueio automático, e portanto **o que ainda não foi guardado perde-se**. Decisão: **perdem-se, com aviso** — o ecrã de ativação diz-o («As alterações não guardadas (por exemplo, uma nota em edição) foram descartadas ao bloquear»). Não se guarda rascunho em disco por causa disto (um rascunho em claro seria pior; um rascunho cifrado exigiria a VEK, que o bloqueio acabou de revogar). Notas e entradas já guardadas não são afetadas.

**4. Registo de sincronização a meio (M4).** O código TOTP é de uso único; se a rede falhar **depois** de o servidor criar o cliente de sincronização (ou a gravação local falhar), o código fica gasto e o cliente órfão ocupa uma vaga do limite de instalações. `DesktopSyncRegistrationService` distingue agora: (a) **recusa definitiva** (`ISyncRegistrationRefusal`: ligação 401, código/cofre 403, limite 409, tentativas 429) — nada foi criado, sem limpeza; (b) **falha incerta** depois de o pedido sair (rede, tempo-limite, resposta inválida) → `SyncRegistrationOutcomeUnknownException`; (c) **gravação local falhada** depois de o servidor responder 201 → `SyncRegistrationNotSavedException`; em (b) e (c) tenta-se, **o melhor possível** e com tempo-limite próprio de 5 s, retirar o cliente órfão com o token de dispositivo (`IDesktopSyncClientCleanupGateway`, `DELETE api/auth/desktop/clients/{id}`), sem nunca mascarar o erro principal e sem registar segredos. A UI diz em pt-PT que o código «pode já ter sido usado», manda esperar pelo código seguinte (30 s) e, se aparecer o limite de instalações, remover a instalação em falta na página da conta (Web). **Limite conhecido:** o servidor atual só aceita aquele `DELETE` com sessão Web (cookie e anti-forgery) e responde 401/403 ao token de dispositivo; a limpeza automática fica por isso **sem efeito até o servidor aceitar o token de dispositivo para retirar um cliente** (alteração em `PocketVault.Web*`, fora desta tarefa e dos agentes em curso). Até lá o caminho que funciona é a mensagem e a remoção manual na conta. Antes desta alteração, uma falha de rede neste pedido nem sequer mostrava mensagem (a exceção `HttpRequestException` era engolida pelo comando).

**Testes:** `ConnectionRenewalTests` (ativação perdida offline bloqueia sem apagar nada; readoção silenciosa com a conta confirmada; desistir sai; ficheiro DPAPI corrompido conta como perdido; exceções não fatais contidas e registadas sem mensagem; banner e bloqueio isolados um do outro; guarda de reentrância não fica presa; mensagens do ecrã), `NotesLifecycleConcurrencyTests`, `VaultSyncCredentialStoreTests` (limpeza do cliente órfão, sem limpeza em recusa definitiva, limpeza que falha nunca mascara o erro, cancelamento), `SyncDesktopRegistrationClientTests`, `SyncRegistrationMessagesTests`. Ver DEV-2026-084.

## Adenda — o servidor aceita o token de dispositivo na retirada do cliente órfão (2026-11-24, revisão .NET M4, parte do servidor)

Estado: **implementado localmente** (sem push, sem migration, nada executado em produção; dados sintéticos). Fecha o limite deixado pela adenda de 2026-11-18: `DELETE /api/auth/desktop/clients/{clientId}` só aceitava sessão Web (cookie + anti-forgery), por isso a limpeza automática do cliente órfão do Desktop recebia 401 e nada acontecia.

A rota passa a aceitar **sessão Web ou token de dispositivo da conta** (o mesmo que o registo `POST /api/auth/desktop/register`): `DesktopAccountBearerEndpoint` faz o middleware resolver o bearer como ligação da conta (cookie e `Authorization` juntos continuam a ser recusados; o bearer de sincronização, o da extensão e um token desconhecido ou revogado dão 401). A **conta e o dispositivo vêm só do token validado**, nunca do pedido. Com token de dispositivo, o cliente tem de pertencer **à conta e a esse dispositivo** (`IDesktopClientStore.RevokeForDeviceAsync`, método com implementação por omissão que recusa); outro dispositivo da mesma conta ou outra conta recebe 404 sem alterar nada. Anti-forgery só se exige com cookie (`RequireWebAntiforgeryOrDesktopAccountBearer`; sem credenciais responde 401); a política de limite `auth` mantém-se. Repetir o pedido dá 404, que o Desktop trata como sucesso.

Testes Kestrel com SQL descartável (`DesktopSyncRegistrationDeviceLinkHttpTests`): retirada pelo mesmo dispositivo e repetição 404; outro dispositivo e outra conta 404 com o cliente intacto; sem credenciais, token desconhecido, misto e bearer de sincronização 401; cookie sem anti-forgery 400 e com anti-forgery 204; dispositivo revogado 401. Mutação (sem o filtro de dispositivo; anti-forgery dispensado para cookie) faz falhar os testes.

## Adenda — origem oficial da edição Desktop (2026-12-01)

A edição pública resolve sempre a origem na raiz de composição e não lê nem escreve `config/server.json`. O domínio PocketVault é `pocketvault.pt`. Na implantação verificada, esse host responde 307 para `www.pocketvault.pt`. A edição Desktop usa diretamente `https://www.pocketvault.pt/`, incluindo nos pedidos autenticados, e os transportes mantêm redirecionamentos automáticos desativados. A configuração alternativa continua disponível por injeção nas composições de desenvolvimento e teste, sem opções na edição pública.

O primeiro arranque continua a exigir ativação em todos os planos. «Iniciar sessão ou criar conta» abre o navegador e reutiliza consentimento, PKCE S256, state e o callback loopback. O Desktop não recebe a palavra-passe da conta. A prova de ativação e o token de conta guardam a origem em DPAPI. Provas e tokens sem origem autenticada ou com origem diferente não são reutilizados. Mesmo quando um ficheiro antigo aponta para o host oficial, esse JSON modificável não prova onde o token foi emitido. Essas instalações autenticam-se novamente uma vez. Uma prova oficial já vinculada permite o arranque offline nas condições existentes.

O ficheiro de configuração antigo e o cofre cifrado permanecem no lugar. A alteração não reescreve o formato de cofre, as chaves ou a palavra-passe mestra. A credencial do protocolo de sincronização, guardada dentro dos metadados cifrados do cofre, continua separada da credencial DPAPI da conta. O seu transporte também usa a origem oficial fixa.

Evidência local: prontidão no host canónico HTTP 204, pedido sintético de autorização HTTP 302 para o login e perfil sem bearer HTTP 401. O MSI Release x64 local foi gerado e extraído em pasta temporária. 210 testes focados passaram. A autenticação fim a fim no alojamento, a captura com Computer Use e a verificação de cada plano com um perfil WPF plenamente ativado continuam pendentes.

## Adenda de 2026-12-04 — ativação deixa de ser obrigatória (direção de 2026-12-02)

Substitui as adendas de ativação obrigatória (2026-11-17/18): o cofre local do Desktop **abre sem conta, sem ativação, sem licença e sem rede**. `App.xaml.cs` já não mostra o ecrã de ativação no arranque, já não corre a revalidação de seis em seis horas nem bloqueia o cofre quando a ligação é recusada. A conta existe só para a Cloud (ligação opcional, sincronização e partilha); o aviso de renovação (`ConnectionRenewalViewModel`) é informativo e só aparece com conta ligada, sem nunca bloquear. `ActivationWindow`, `ActivationViewModel` e `ActivationRevalidator` ficam sem utilização no arranque e são candidatos a remoção numa fatia própria (os testes ainda os cobrem). Os dados locais não são tocados e `%LOCALAPPDATA%PocketVault` nunca é apagado.
