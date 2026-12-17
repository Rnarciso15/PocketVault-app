# ADR-0107 — Ícone do PocketVault nos campos de login e de criação de conta (extensão 0.2)

- **Estado:** **Aceite** (2026-12-13, após revisão de segurança interna: secção 8; sem parecer externo) — ideia do proprietário (chat, 2026-12-13); o proprietário decidiu incluí-lo na própria 0.1.0 da loja (ícone desligado por omissão, interruptor nas Definições).
- **Data:** 2026-12-13. **Âmbito:** extensão do browser (`src/PocketVault.BrowserExtension`).
- **Relacionada:** [ADR-0088](ADR-0088-permissao-opcional-para-pedido-de-guardar.md) (host permission opcional e content script registado em runtime), [ADR-0090](ADR-0090-escrita-da-extensao-e-decisoes-de-publicacao-2026-11-12.md), [security-invariants](../security-invariants.md), [CHROMEWEBSTORE.md](../release/chrome-web-store/CHROMEWEBSTORE.md).
- **Sem alteração** de formato do cofre, criptografia, servidor ou migrações.

## 1. Contexto

Hoje o preenchimento faz-se abrindo o popup e carregando em «Preencher». O proprietário quer um ícone do PocketVault
**dentro** dos campos de utilizador e password: um clique abre uma lista rápida das credenciais do site para entrar
sem sair da página, e, num formulário de criação de conta, o mesmo ícone junto ao campo da password oferece uma
password gerada. É o padrão dos outros gestores.

O que existe: `activeTab` + `scripting.executeScript` só após gesto no popup; um content script registado em runtime
para a barra «Guardar password?» (dormente, desligada na 0.1.0); `optional_host_permissions` limitada ao servidor.
A extensão **não** tem hoje acesso a todos os sites, e a ficha da loja assenta nisso (menor privilégio).

## 2. Decisão proposta

| # | Decisão | Justificação |
|---|---|---|
| 1 | **Funcionalidade opcional, desligada por omissão**, com um interruptor nas Definições do popup («Mostrar o ícone nos campos de login»). | Quem não a quer não concede acesso a sites; a 0.1.0 e a justificação de permissões mantêm-se verdadeiras. |
| 2 | **Permissão `https://*/*` pedida só ao ligar o interruptor** (`optional_host_permissions`, `permissions.request` com gesto do utilizador), como no ADR-0088; recusar deixa tudo como está. Apenas HTTPS (e loopback de ensaio); nunca `http:` público. | Mantém `host_permissions` obrigatórias vazias; o consentimento é explícito e revogável pelo Chrome. |
| 3 | **Content script registado em runtime** (`registerContentScripts`, mundo `ISOLATED`, `document_idle`), com `excludeMatches` do servidor PocketVault. Só deteta campos; **não lê nem envia valores** de campos, URL completa nem conteúdo da página ao worker. | Reaproveita o mecanismo e a deteção de formulários (`form-detection.js`, `login-form.js`) já testados. |
| 4 | **O ícone e a lista rápida vivem num iframe `chrome-extension://`** (como a barra do ADR-0088), com recurso acessível limitado ao ficheiro do menu e às mesmas origens. A página só vê um contentor; não lê o iframe. | Impede que o JavaScript da página leia as credenciais mostradas ou aceda ao menu. |
| 5 | **O worker é a autoridade:** a lista de credenciais vem do worker pela origem **do frame de topo verificada pelo browser** (não por texto enviado pelo content script); o preenchimento passa pelo fluxo atual (`FILL_CREDENTIAL`), com escolha explícita do utilizador. | Mantém o isolamento entre origens e o comportamento já testado perante bloqueio do cofre, expiração e erros. |
| 6 | **Só eventos confiáveis:** `isTrusted`, ícone visível e sem oclusão (IntersectionObserver v2, como no gate do ADR-0088), tempo mínimo de permanência do ponteiro/foco antes de aceitar o clique, e fecho em caso de adulteração do contentor. Sem preenchimento automático ao carregar a página. | Defesa contra clickjacking e contra páginas que simulam cliques. |
| 7 | **Sem preenchimento em iframes de outra origem** nem em campos escondidos ou fora do ecrã; credenciais só para o registo-domínio correspondente (a correspondência atual do worker). | Evita exfiltração por formulários ocultos ou incorporados. |
| 8 | **Criação de conta:** o ícone junto à password sugere uma password gerada **localmente** (o gerador existente, `RandomNumberGenerator`/`crypto.getRandomValues`, sem `Math.random`). A password só é escrita no campo por ação do utilizador e **não é guardada** no cofre por esta funcionalidade (guardar fica no «Guardar password?», ADR-0088/0090, ainda dormente). | Não acrescenta escrita no cofre nem alarga a superfície de segurança. |
| 9 | **Cofre bloqueado:** o ícone abre um estado «Desbloqueia o PocketVault» (sem pedir a password mestra na página); desbloquear continua no popup. | A password mestra nunca é introduzida num contexto que a página possa observar. |
| 10 | **Acessibilidade e estilo:** o ícone é alcançável por teclado, com nome acessível, respeita `prefers-reduced-motion` e o Design System; sem animações em iframes injetados que o `styleIntact` não admita. | Requisitos do projeto e do `web-csp-security`. |

## 3. Alternativas

- **Menu de contexto / atalho de teclado** (`commands`): sem acesso a todos os sites; fica como complemento barato e pode sair antes (atalho para preencher o formulário atual com `activeTab`).
- **Content script estático em `<all_urls>`:** rejeitada; pede a permissão na instalação e anula o argumento de menor privilégio.
- **Ícone injetado diretamente na página (sem iframe):** rejeitada; a página poderia ler e manipular o menu.

## 4. Consequências

- A Chrome Web Store passa a ver uma permissão de host opcional ampla: a justificação tem de ser atualizada no painel
  e em `CHROMEWEBSTORE.md`, e a revisão da Google pode demorar mais. A 0.1.0 não é afetada.
- A política de privacidade mantém-se verdadeira (nada novo é recolhido ou enviado), mas deve mencionar o ícone nos campos quando for lançado.
- A superfície de ataque cresce (código em páginas arbitrárias): justifica a revisão da secção 6 antes de qualquer lançamento.

## 5. Testes previstos

Deteção de campos (login, criação de conta, SPA, iframes, campos ocultos); isolamento entre origens e lookalikes;
clickjacking (oclusão, opacidade, recorte, translação; reutilizar o ensaio IOv2 do `browser-save-prompt-smoke.mjs`);
cofre bloqueado e sessão expirada; permissão recusada; ausência de erros de CSP; teclado e leitor de ecrã; Chrome real.

## 6. Pré-requisitos antes de «Aceite»

1. Revisão de segurança da superfície nova (o mesmo critério do gate `POCKETVAULT_ENTRY_WRITE_SECURITY_REVIEW_APPROVED`, mas para o preenchimento inline).
2. Decisão do proprietário sobre o âmbito da permissão (`https://*/*` opcional, como proposto).
3. Primeira aprovação da 0.1.0 na loja, para não misturar as duas revisões.

*Atualização 2026-12-13:* (1) cumprido internamente (secção 8, sem parecer externo); (2) decidido pelo proprietário; (3) dispensado pelo proprietário, que pediu a funcionalidade na própria 0.1.0.

## 7. Estado

Implementado em 2026-12-13 (extensão, sem alterações ao servidor, cofre ou criptografia):

- Modo de build `POCKETVAULT_INLINE_ICON=off|on|test` (omissão `off`): `on` acrescenta `https://*/*` às `optional_host_permissions` e expõe só `inline/menu.html` como recurso acessível; `test` acrescenta loopback para ensaios. A validação estrita do manifesto/`build-config.js` mantém-se; não liga o «Guardar password?» nem `POCKETVAULT_ENTRY_WRITE_SECURITY_REVIEW_APPROVED`.
- Content script registado em runtime (`pocketvault-inline-icon`, mundo ISOLATED, só frame de topo, `excludeMatches` do servidor), apenas com o interruptor ligado e a permissão concedida. A permissão de sites é partilhada com o «Guardar password?» e só é libertada quando nenhuma das funcionalidades a usa.
- Menu numa iframe `chrome-extension://` (`inline/menu.html#login|#register`). Remetente novo e estreito: `sender.tab` presente, `frameId > 0`, `sender.url` exatamente o menu (com um dos dois fragmentos); mensagens limitadas a `GET_STATUS`, `GET_VAULT_STATUS`, `LIST_VAULTS`, `LIST_MATCHING_CREDENTIALS`, `FILL_CREDENTIAL` e **`INLINE_FILL_PASSWORD`** (acrescentada: entrega ao frame de topo a password gerada localmente, sem `postMessage` e sem a guardar no cofre). Nunca `VAULT_UNLOCK`, copiar password nem escritas no cofre. O worker exige que o pedido corresponda ao separador ativo e recusa o menu com a funcionalidade desligada.
- Defesas de clickjacking reutilizadas do «Guardar password?» (`createActivationGate`, IntersectionObserver v2, só eventos `isTrusted`); o content script fecha o menu se o estilo/`src` da iframe for adulterado. Cofre bloqueado: «Desbloqueia o PocketVault», sem pedir a password mestra. Início de sessão só com `allowSubdomains:false`.
- Detecção: campos de pagamento, OTP, pesquisa, ocultos, desativados e só de leitura excluídos; nunca lê valores.
- Testes: `npm test` (411 testes) e ensaios em Chrome real com dados sintéticos (`tests/browser-inline-icon-smoke.mjs` e `npm run test:browser:inline-icon`, cofre completo): interruptor desligado por omissão, lista e preenchimento sem submeter, mensagens forjadas ignoradas, adulteração e Escape fecham o menu, password gerada só após clique de confiança, funciona sob CSP estrita da página.

**Por verificar:** pedido real de permissão opcional no Chrome (os ensaios concedem-na numa cópia descartável); teclado/leitores de ecrã além de Escape e Alt+Seta; Edge.

**Achado fora do âmbito:** o `frameStyle` da barra «Guardar password?» (`save-prompt/content.js`) usa o atalho `background: transparent` com `styleIntact`; o Chrome serializa-o como `none`, o que fechou o menu novo até passar a `background-color`. Não foi corrigido nem verificado na barra (o ensaio `--save-prompt-e2e` falhou por temporização de foco, «chrome focused save page», sem diagnóstico de causa).

## 8. Revisão de segurança (2026-12-13)

Feita internamente, por um agente auditor sobre o diff (`55083f90..HEAD`) com leitura do código; autorizada pelo proprietário. **Não é parecer externo nem auditoria independente.** Não foram abertos o modo `on` do «Guardar password?» nem o gate `POCKETVAULT_ENTRY_WRITE_SECURITY_REVIEW_APPROVED` (a escrita no cofre é outro assunto).

**Corrigido nesta revisão**
- **M1 (médio):** `inline/menu.html` é recurso acessível, logo qualquer página HTTPS podia embuti-lo e fazê-lo falar com o worker (oráculo sem cliques: extensão instalada, sessão, cofre aberto, nº de credenciais do próprio host). Agora o worker só serve um menu que o content script reivindicou: clique confiável → `INLINE_MENU_CLAIM` (nonce, canal runtime) → o nonce segue para o iframe por `postMessage` dirigido à origem da extensão → o iframe prova-o com `INLINE_MENU_HELLO` → o worker associa (separador, frame, documento), uma só vez, com expiração. Sem o nonce o menu não arranca nem envia nada. O tipo (`login`/`register`) tem de coincidir com o fragmento e com os pedidos permitidos. (`src/worker/inline-menu-claims.js`.)
- **M2 (médio):** a deteção de adulteração só via o atributo `style`. Passou a verificar também, de 250 em 250 ms e nas mutações, o estilo calculado (opacidade, `transform`/`translate`/`rotate`/`scale`, filtros, mistura, máscaras, `zoom`…) do iframe e do `<html>`, e que o iframe continua filho direto de `<html>`; qualquer desvio fecha o menu.
- **B2:** `INLINE_APPLY_PASSWORD` exige agora `sender.url` do worker e a entrega fixa o `documentId` do documento que reivindicou o menu.
- **B3:** três passwords sem marcação (alteração de password) já não recebem ícone.

**Confirmado sem problemas (leitura do código):** remetente exato e conjunto fechado de tipos (nunca desbloquear, copiar nem escrever no cofre); `requiredTabId` e re-validação do URL do separador em cada passo; só nomes e utilizadores chegam ao menu, as passwords do cofre nunca; password gerada sem `postMessage`; content script em mundo ISOLATED, shadow DOM fechado, só `isTrusted`; permissão opcional pedida em gesto e libertada só quando nenhuma funcionalidade a usa; sem `eval`/`innerHTML`/código remoto.

**Risco residual aceite (baixo)**
- **B1:** o recurso acessível permite detetar que a extensão está instalada (o ID é público) e o nó do ícone é identificável quando existem campos; `use_dynamic_url` foi adiado porque muda o URL que o worker valida. Sem fuga de dados.
- **B4:** sem limite de taxa por menu; mitigado por M1 (só o menu reivindicado fala com o worker).
- **B5:** a altura do menu revela à página, depois de um clique do utilizador, o número aproximado de credenciais do próprio host.

**Verificação:** `npm test` (421), `tests/browser-inline-icon-smoke.mjs` (inclui menu embutido pela página sem arrancar, `translate` por CSS e mover o iframe) e `npm run test:browser:inline-icon` (cofre sintético) em Chrome real.

**Por rever:** parecer externo; o pedido real da permissão opcional na interface do Chrome; teclado/leitores de ecrã em profundidade; Edge; a barra «Guardar password?» (achado `background: transparent` da secção 7).
