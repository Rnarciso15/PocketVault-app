# Guia do Design System PocketVault (PT-PT)

Estado: 2026-11-05. Marcado **[implementado]** o que existe e foi verificado; **[especificado]** o que é só contrato para implementar.

## 1. Filosofia
Sóbrio, legível, seguro. Grafite escuro com acento azul; ícones antes de texto decorativo; animação discreta. A segurança nunca cede à estética (CSP, foco visível, nada de recursos externos).

## 2. Logótipo e marca
Marca oficial: o **P azul** de `branding/`. O cadeado histórico não se usa. Tamanhos do logótipo em `size.logo.*` (tokens), com variantes ≤700 px e ≤360 px. Não deformar, não recolorir, não adicionar sombras. **[implementado]** nos tokens e no rodapé.

## 3. Cores
Primitivos (`color.graphite.950–050`, `color.blue.*`, estados) nunca são usados diretamente nas interfaces; usam-se semânticos: `color.surface.*`, `color.text.*`, `color.border.*`, `color.accent.*`, `color.focus.*`, `color.status.*`. Só grafite. Pares texto/fundo têm contraste mínimo validado em `tests/tokens.test.mjs` (AA 4,5:1 texto, 3:1 elementos de interface, 7:1 texto principal). **[implementado]**

## 4. Tipografia
Pilha `font.family.sans` (a da landing). Escala em `typography.json`; `line-height` explícito; não herdar valores por acaso. **[implementado]**

## 5. Espaçamento e geometria
Escala `spacing.*`, gutter responsivo (`$responsive`), raios `radius.*`, traços `stroke.*`, sombras `shadows.*`, breakpoints `breakpoints.json` (1920/1440/768/390/360 validados). **[implementado]**

Alvos (S0, 2026-11-13): `size.target` 44 px (toque), `size.target-pointer` 32 px (rato, piso Desktop), `size.target-min` 24 px (WCAG 2.5.8) e `space.target-gap` 8 px entre áreas vizinhas. Elevação: `elevation.rest|floating|modal` apontam para `shadow.none|md|dialog`; `shadow.drawer` é a sombra da gaveta; nenhuma sombra é `inset`. **[definido; consumidores nas fatias S1-S7]**

## 6. Componentes
| Componente | Estado | Contrato resumido |
|---|---|---|
| Rodapé | **[implementado]** | `components/footer`: dados PT/EN + `renderFooter({lang, context, logoSrc, brandHref})`. Landing e Help partilham o mesmo; o Help acrescenta a coluna «Documentação» com páginas reais. Funciona sem os outros sites no ar (ligações absolutas, sem scripts remotos). |
| Navbar | **[implementado no Help; landing é a referência]** | Contrato canónico (abaixo). Verificado por `npm run compare-navbar`: as diferenças restantes entre landing e Help são só as da variante «documentação». |
| Botões | [especificado] | primário (`accent.fill`), secundário (contorno `border.control`), terciário (texto); estados default/hover/focus-visible/active/disabled/loading. |
| Ligações | [especificado] | `text.link`, sublinhado ao foco/hover, anel `focus.ring` 3 px. |
| Campos, pesquisa, formulários | [especificado] | `border.control`, erro `status.danger` com texto e ícone (nunca só cor), etiqueta sempre visível. |
| Cartões, badges, alertas | [especificado] | superfícies `surface.primary/raised`, estados `status.*-subtle`. |
| Modais, menus, separadores, tooltips | [especificado] | foco preso/devolvido, `Esc` fecha, `aria-*` corretos. |
| Breadcrumbs, barra lateral, tabelas, blocos de código, paginação | [especificado] | seguir tokens; tabelas com cabeçalhos semânticos. |
| Estados vazio/erro/carregamento | [especificado] | texto claro, sem animação obrigatória. |

### Contrato da navbar (2026-11-05)
**Partilhado (landing e Help):** fundo `color.surface.header`; contorno inferior `color.alpha.white-18`; wordmark «Pocket**Vault**» (`font.size.brand` 24/22/20 px conforme ≤1100/≤360 px, peso 700, `letter-spacing.brand`, «Vault» peso 400); logótipo `size.navbar-logo` (40/36/32 px) com raio `radius.md`; ligações 15 px / peso 600 / `color.text.nav`, hover `color.text.nav-hover` sobre `color.alpha.white-10`, raio `radius.compact`, alvo mínimo 44 px (`size.target`), padding `clamp(10px, 1.2vw, 16px)`; anel de foco `color.focus.ring`; menu recolhido em ≤700 px.
**Variante oficial «documentação» (Help Center):** altura `size.header-compact` 64 px (`size.header-compact-mobile` 60 px) em vez de `size.header` 80 px, `position: sticky` com desfoque em vez de `fixed`, e elementos funcionais próprios (pesquisa, seletor de idioma, subtítulo «Centro de ajuda»). Justificação: o Help é uma superfície de leitura longa com navegação lateral; 16 px a menos de altura fixa poupam espaço útil sem tocar na identidade. Nota: a landing declara 72 px na regra base mas o valor efetivo é 80 px (`styles.css`, `min-height: 80px`); o token regista o valor medido.

Regra: componentes equivalentes comportam-se de forma equivalente em todas as plataformas. No WPF cria-se um controlo nativo com os mesmos tokens (`PvDs.*`); não se força HTML.

Iconografia e terminologia entre plataformas: ver [iconografia.md](iconografia.md) (2026-12-13).

## 7. Estados
Todos os interativos definem: default, hover, focus-visible, active, disabled, loading, error, success. O foco nunca é removido sem substituto visível.

## 8. Movimento
Tokens `motion.*`; transições curtas, sem efeitos decorativos contínuos. Com `prefers-reduced-motion: reduce` as transições/animações são removidas. (Nas validações automáticas emulou-se `reduce`.)

Tokens de movimento (S0, 2026-11-13). Na app (cofre Web, Desktop, popup) toda a duração é ≤ 200 ms: `press` 80 ms, `exit` 120 ms (sempre mais curta do que a entrada), `fast` 160 ms, `base` 180 ms e `attention` 200 ms (abanão de erro). `slow` (460 ms) e `slower` (560 ms) são só do site público. Curvas: `enter` para entradas, `exit` (`cubic-bezier(0.4, 0, 1, 1)`, já não `ease-out`) para saídas e `move` para reposicionamento. Deslocamento da app `distance.shift` 4 px (`distance.enter` 8 px é público). Escalas `scale.press` e `scale.dialog` 0,98 (tipo `number`, sem unidade; o gerador WPF emite `Double`). `stagger.step` 30 ms e `stagger.max` 150 ms são só do site. Movimento discreto na app e expressivo só no site (decisão do proprietário, 2026-11-13). **[definido; consumidores nas fatias S1-S7]**

## 9. Responsividade
Mobile-first; validado em 1920/1440/768/390/360 px sem transbordo horizontal no Help Center e na landing (`evidence/pages/pages-validation.json`).

## 10. Acessibilidade
Objetivo WCAG 2.2 AA; **não se afirma conformidade**. Executado: contraste calculado dos tokens; anel de foco de 3 px nas ligações do rodapé; menu móvel com `aria-expanded`; ausência de transbordo; sem erros de consola. **Não executado:** leitor de ecrã, zoom 200–400 %, auditoria completa de teclado, ferramenta axe/Lighthouse.

## 11. Segurança e CSP
Sem `unsafe-inline`/`unsafe-eval`, sem scripts ou manipuladores em linha, sem atributos `style`, sem recursos externos, sem scripts visuais de terceiros; HTML não higienizado proibido. Testado no Help (`help-center.test.mjs`) e na landing (`landing-parity.test.mjs`).

## 12. Adaptações por plataforma
- **Landing / Help:** CSS custom properties `--pv-*` + aliases históricos. **[implementado]**
- **Web app / admin:** **[apenas especificado — bloqueado por posse]**. Todas as 101 cores literais estão em `src/PocketVault.Web/wwwroot/tokens.css` (61 valores distintos, 22 coincidem com tokens); o tema claro existe em `.admin-app[data-theme="light"]` e `[data-vault-theme="light"]`, com alternador de utilizador em `Client/ui/theme-preference.js`, `Vault.razor` e `Account.razor`. Remover o tema claro altera ficheiros que as worktrees `consolidacao-20261104` e `desktop-web-account-vertical` também modificam e exige testes .NET/cliente; não foi feito. Plano em `docs/design-system-2026-11-05.md`.
- **Desktop WPF:** **[infraestrutura integrada, sem alteração visual]** `generated/PocketVaultTokens.xaml` está ligado a `App.xaml` (chaves `PvDs.*`, sem colisão com `Pv.*`); compila e os testes de design do Desktop passam (17/17). Nenhuma página o consome. A paleta `Pv.*` (#0F1014, «Slate & Azul», `docs/redesign`) difere do grafite oficial (#222428): convergir muda toda a aparência e exige decisão do proprietário e testes visuais.
- **Extensão:** **[integrado e testado por testes unitários]** o popup é só grafite e consome `extension-tokens.css` (copiado como `pv-tokens.css` pelo build); removidos o modo claro e o `prefers-color-scheme`. 129/129 testes unitários passam. O E2E em browser real (`npm run test:browser`) não concluiu neste ambiente (falha no desbloqueio offscreen, anterior a qualquer verificação de aspeto): **não validado visualmente em Chrome/Edge**. Página de opções: não existe.
- **Email:** **[apenas contrato]** `generated/email-tokens.json` (hex plano, Arial, sem `var()`/gradientes). Não existe infraestrutura de templates nesta branch (o trabalho vive na worktree `pocketvault-email-phase5`). Tipos a cobrir: confirmação de conta, segurança, MFA, recuperação, convites familiares, suporte e faturação. Estrutura: tabela de 600 px, fundo `canvas`, cartão `card`, texto `textPrimary`, botão `button`/`onButton`, rodapé `footer`; sem JavaScript, sem imagens essenciais, texto alternativo e versão em texto simples.

## 13. Como contribuir
1. Procurar token/componente existente. 2. Se faltar, propor token com justificação em `tokens/` e teste. 3. `npm run build`, `npm test`. 4. Capturas reais para alterações visuais. 5. Atualizar este guia.
