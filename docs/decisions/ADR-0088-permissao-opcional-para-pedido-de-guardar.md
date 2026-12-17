# ADR-0088 — Permissão opcional de host e recurso acessível para o pedido «Guardar password?» (2026-11-12)

Estado: **proposto** (implementado na extensão, **dormente**: não pode ser ativado enquanto o servidor não conceder escrita à extensão). Revisto em 2026-11-13 após o parecer de segurança independente: a superfície só é declarada no manifesto com a funcionalidade ativa. Pertence à T23 (adenda de 2026-11-11 do plano de fecho). Não autoriza publicação nem alteração do servidor.

## Contexto

O pedido «Guardar password?» tem de ver o envio de um formulário de início de sessão **antes** de a página navegar. `activeTab` só vale depois de um gesto do utilizador na extensão, por isso é necessário um content script persistente em páginas arbitrárias. Instalar a extensão com `host_permissions` ou `content_scripts` obrigatórios daria acesso a todos os sites a quem só quer preencher credenciais.

## Decisão

| # | Decisão | Justificação |
|---|---|---|
| 1 | **`optional_host_permissions`** `https://*/*` além da origem exata do servidor, **só no modo de build `on`** (com porta de envio); o modo `off` (omissão, dormente) declara apenas a origem exata do servidor. O loopback `http://localhost/*`, `http://127.0.0.1/*` existe só no build de ensaio `test`. Pedidas em runtime, no gesto do utilizador, em Definições → «Guardar passwords». | Sem permissão não há content script nem acesso às páginas. Enquanto a funcionalidade está dormente a permissão larga não consta do manifesto. Não há `<all_urls>`, `http://*/*` nem `file:`. |
| 2 | **Registo dinâmico** do content script (`scripting.registerContentScripts`, frame de topo, mundo `ISOLATED`, `document_idle`), com `excludeMatches` da origem do servidor PocketVault. | A permissão `scripting` já existe. O script só existe com a opção ativa e a permissão concedida; desativar remove o registo e devolve a permissão. |
| 3 | **`web_accessible_resources`: só `save-prompt/bar.html`**, para as mesmas origens, **só nos modos `on` e `test`** (o `off` não o declara). | A barra é um iframe de origem `chrome-extension://`: a página não lê, não estiliza nem forja os seus eventos. Os restantes ficheiros são da própria origem da extensão e não precisam de ser acessíveis. |
| 4 | **Sem permissões novas** em `permissions` (continuam `storage`, `identity`, `offscreen`, `activeTab`, `scripting`) e sem alterar a CSP das páginas da extensão. | Cada acréscimo seria uma permissão instalada para todos os utilizadores. |
| 5 | **A funcionalidade fica indisponível** (checkbox desativada, nenhuma permissão pedida) enquanto não existir caminho de escrita. | O servidor só concede `vault.read` à extensão (`ExtensionAuthOptions`, endpoint de token, `CHECK` das tabelas `extension_*`). Pedir acesso a todos os sites para depois não poder guardar seria enganador. |

## Consequências e riscos

- Concedida a permissão, a extensão passa a poder correr scripts em qualquer site HTTPS: é o custo de ver o envio dos formulários. O utilizador pode desligar a opção a qualquer momento (remove registo e permissão).
- Com o modo `on`, `bar.html` acessível a páginas HTTPS permite **detetar a extensão**, mesmo sem a opção ativa (`web_accessible_resources` não depende da permissão de host); o modo dormente `off` não expõe este recurso. Risco residual aceite para `on`; `use_dynamic_url` não foi adotado porque o worker compara `sender.url` com `runtime.getURL(...)` e o comportamento não foi validado em browser real.
- Para ativar é preciso, **antes**, um ADR do servidor para o scope `vault.write` da extensão (migração explícita dos `CHECK`, rotas de escrita com autorização Bearer da extensão, gates de backup/restauro e `Vault:WritesEnabled`) e uma porta `upload` na extensão. Aumenta o impacto de um token de extensão comprometido (passa de leitura a escrita): decisão do proprietário.

## Alternativas rejeitadas

`host_permissions` ou `content_scripts` estáticos (acesso a todos os sites na instalação); shadow DOM fechado no content script (a página pode observar/clicar por eventos sintéticos e herda estilos); injetar só com `activeTab` (não vê o envio); `webRequest`/`declarativeNetRequest` (permissões mais fortes e sem acesso aos campos).

## Verificação

`npm test` na extensão (manifesto, build, definições, barra, serviço, deteção) e `tests/browser-save-prompt-smoke.mjs` em Chrome real (o Edge não arrancou em 2026-11-13; ver documento). A sonda do smoke mede o IOv2 real (oclusão, opacidade, recorte, translação para fora do ecrã). Ver [extension-save-password-prompt-2026-11-11.md](../extension-save-password-prompt-2026-11-11.md).
