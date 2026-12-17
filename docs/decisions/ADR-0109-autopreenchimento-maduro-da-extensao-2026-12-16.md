# ADR-0109 — Autopreenchimento mais maduro na extensão (duas etapas, shadow DOM, correspondência por site, atalho)

- **Estado:** Aceite para implementação local (2026-12-16); sem publicação, sem push, sem alterações ao servidor, ao cofre ou à criptografia.
- **Âmbito:** `src/PocketVault.BrowserExtension`. Adenda ao [ADR-0107](ADR-0107-icone-do-pocketvault-nos-campos-de-login-2026-12-13.md) (ícone/menu) e ao [ADR-0088](ADR-0088-permissao-opcional-para-pedido-de-guardar.md) (permissões opcionais).
- **Relacionada:** [ADR-0090](ADR-0090-escrita-da-extensao-e-decisoes-de-publicacao-2026-11-12.md), [ADR-0108](ADR-0108-revisao-de-seguranca-da-escrita-da-extensao-2026-12-13.md), [security-invariants](../security-invariants.md).

## 1. Contexto e lacunas auditadas

O proprietário comparou a extensão com o Bitwarden e o Proton Pass. A auditoria do código (2026-12-16) encontrou, com evidência:

| # | Lacuna | Evidência |
|---|---|---|
| L1 | Só preenchia formulários `<form>` com **exatamente** um utilizador e uma password: sem login em duas etapas (e-mail, depois password) | `src/autofill/content-script.js` (`findLoginFields`: `passwords.length === 1 && usernames.length === 1`) |
| L2 | Campos fora de `<form>` (SPAs) e dentro de shadow roots abertos não eram detetados; o ícone idem | `root.forms` no content script; `document.querySelectorAll("input")` sem descer a shadow roots em `inline/content.js` |
| L3 | A password era entregue ao content script mesmo quando só o campo do utilizador ia ser preenchido | `handleContentReady` devolvia sempre `username` e `password` |
| L4 | Endereço guardado sem esquema («example.com») nunca correspondia; entrada `http://` guardada antes de o site passar a HTTPS também não; `www.` ≠ domínio sem `www` | `parseHttps` em `site-match.js` recusava tudo o que não fosse `https:` completo |
| L5 | Sem atalho de teclado para preencher; sem feedback quando não há correspondência fora do menu | não existia `commands` no manifesto |
| L6 | Eventos de preenchimento só `Event("input")`/`Event("change")`, sem foco nem `InputEvent` | `setField` |
| L7 | O ícone não aparecia na primeira etapa de um login em duas etapas (só havia utilizador) | `findTargets` exigia sempre uma password |
| L8 | Feedback do preenchimento parcial inexistente (o menu fechava sem dizer o que faltava) | `menu-controller.fill` |

Não são lacunas (já existiam e ficam): correspondência exata de host+porta, subdomínios só com consentimento explícito (`requiresSubdomainConsent`), HTTP nunca preenchido, lookalikes/punycode recusados, só frame de topo, só eventos `isTrusted`, defesas anti-clickjacking, pesquisa em todo o cofre no popup.

## 2. Decisões

| # | Decisão | Justificação |
|---|---|---|
| 1 | **Três etapas de preenchimento** (`FULL`, `USERNAME`, `PASSWORD`). O content script pede ao worker **só a etapa detetada** (`CONTENT_FILL_READY.step`) e o worker devolve só o que a etapa precisa: na etapa do utilizador a password **não sai do worker**; na da password o utilizador não é repetido. Etapa desconhecida → recusa antes de decifrar. | Menor exposição: uma página que esconda o campo da password não recebe a password. |
| 2 | **Deteção** por grupos (`<form>`, shadow root aberto, ou campos soltos do documento). Um grupo completo vence campos soltos (pesquisa, newsletter); sem ele, só **uma** etapa inequívoca serve. Um campo de password isolado com `autocomplete=new-password` nunca é preenchido com credencial guardada. Exclui pesquisa, OTP/`one-time-code`, newsletter/cupão/contacto, pagamentos. | Evita preencher o campo errado; mantém o comportamento anterior quando existe um formulário completo. |
| 3 | **Shadow DOM aberto** (até 3 níveis, até 600 campos) e visibilidade/opacidade/recorte a atravessar o anfitrião. Shadow roots fechados continuam inacessíveis (por desenho do browser). Cada raiz aberta é observada para SPAs. | Web components são comuns em páginas de login modernas. |
| 4 | **Ícone na 1.ª etapa**: só com `autocomplete=username` explícito, ou um único campo de texto com pista de utilizador num grupo sem mais campos e que seja o único da página. | Sem ícone em formulários de registo/contacto/newsletter. |
| 5 | **Eventos compatíveis com React/Vue/Angular**: foco, setter nativo do protótipo e `InputEvent`+`change` que fazem bolha; sem blur nem submissão. Campos `readonly`/`disabled` continuam recusados (não se retira `readonly`). | Frameworks com valor controlado ignoram `.value` direto. |
| 6 | **Correspondência por site** (`site-match.js`): (a) endereço sem esquema = HTTPS nesse host exato (só quando parece um nome de domínio com ponto; `localhost`, texto livre, `utilizador@host` e outros esquemas são recusados); (b) credencial `http://` serve a **mesma** origem em `https://` (upgrade), nunca uma página `http:`; (c) `www.x` ≡ `x` apenas quando `x` é um domínio registável (nunca em sufixos públicos como `github.io`/`co.uk`); subdomínios continuam a exigir consentimento. Portas têm de coincidir. | Fecha as falhas mais comuns de endereços antigos sem alargar a confiança a outro anfitrião. |
| 7 | **Atalho de teclado** `fill-login` (sugestão `Alt+Shift+L`, redefinível em `chrome://extensions/shortcuts`): o gesto concede `activeTab`; com **uma** correspondência (sem subdomínios) preenche; com várias abre o popup (nunca adivinha); sem correspondência, cofre bloqueado ou sessão terminada, indica-o no distintivo e título do botão (`✓`, `0`, `!`, `×`, número). Sem permissões novas. | Equivalente ao atalho dos outros gestores; reaproveita todas as verificações do `fillCredential`. |
| 8 | **Feedback por etapa** no menu (fica aberto 3,5 s com a mensagem em `role=status`/`aria-live=polite`: «Utilizador preenchido. Na etapa seguinte, volta a escolher esta conta para a password.») e no popup. | O utilizador percebe que falta a segunda etapa. |

## 3. Fora de âmbito e porquê

- **iframes do mesmo site:** continuam sem ícone nem preenchimento (ADR-0107 §2.7). Permitir `allFrames` multiplica a superfície (anúncios/embeds no mesmo site) e exigiria `frameId` verificado de ponta a ponta. **Decisão do proprietário** se quiser avançar (ver §6).
- **TOTP/códigos:** o formato de entradas da extensão (`vault-entry-encryption`) não transporta o segredo TOTP que o Core tem para o Desktop. Não se inventou formato nem se tocou na criptografia; fica como trabalho futuro com ADR próprio.
- **Ordenação por uso recente:** exigiria guardar localmente quando cada `entryId` foi usado (metadado novo no browser). Não implementado; ver §6.
- **Vários URLs por credencial:** o modelo de entrada tem um só `url`; alterá-lo é mudança de formato (ADR + migração). Não feito.
- **Aviso em desvios de host/redirecionamentos:** a regra é recusar em silêncio fora do host exato; o popup mostra o aviso de consentimento para subdomínios. Aviso ativo em páginas de phishing exigiria lista de sites e entra em conflito com «sem recolha». Não feito.
- **Escrita de entradas e «Guardar password?»:** inalterados e dormentes.

## 4. Segurança

- A palavra-passe principal e os campos decifrados continuam só no documento offscreen; o worker vê uma credencial apenas no momento do preenchimento (como antes) e agora **menos** dela.
- Validação de mensagens: `CONTENT_FILL_READY.step` ∈ {`FULL`,`USERNAME`,`PASSWORD`}; `FILL_CREDENTIAL` devolve `step` só se válido; sem novos tipos de mensagem do menu nem do popup.
- **CSP:** inalterada (`default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; … object-src 'none'; base-uri 'none'; form-action 'none'`). Sem estilos em linha nem `<style>` nas páginas; sem recursos acessíveis novos. O manifesto só ganha `commands` (sem permissões novas; `host_permissions` obrigatórias continuam vazias).
- Os modos de build `POCKETVAULT_INLINE_ICON` e `POCKETVAULT_SAVE_PROMPT` mantêm-se; o preenchimento por popup/atalho não depende deles.

## 5. Testes

Unitários (`npm test`): deteção em duas etapas, campos soltos, shadow DOM, ambiguidade, `new-password`, OTP/pesquisa/newsletter, entrega mínima por etapa e recusa de etapa inválida, correspondência (sem esquema, http→https, `www.`, sufixos públicos, lookalikes), `shortcut-fill`, menu e mensagens PT/EN. E2E em Chrome real (`--inline-icon-e2e`): duas etapas com SPA, campos soltos criados tarde, shadow DOM aberto e iframe (sem ícone).

## 6. Decisões que dependem do proprietário

1. Atalho sugerido (`Alt+Shift+L`) — alterável a qualquer momento.
2. Permitir iframes do mesmo site (recomendado manter «não» até haver caso concreto).
3. Guardar «último uso» por entrada localmente para ordenar o menu (metadado novo no browser; pode alterar a política de privacidade).
4. Formato do segredo TOTP na extensão (precisa de ADR e compatibilidade com o Desktop).
