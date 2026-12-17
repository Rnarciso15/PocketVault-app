# Auditoria UI/UX entre plataformas — 2026-12-13

Âmbito: Desktop WPF, Web, site `marketing/`, emails. Extensão (popup, save-prompt) **não tocada**. Convenções registadas em `design-system/guidelines/pt-PT/iconografia.md`.

## Inconsistências por impacto

1. **Iconografia Web ≠ Desktop** (alto): gerador era um «dado» na Web e `Sparkle` no Desktop; palavras-passe era uma grelha na Web e `Key` no Desktop; «Partilhas/Partilhar» usava o ícone de ligação externa; «Avaliar» usava o lápis (= editar).
2. **Vocabulário de apagar** (médio): Desktop misturava «Eliminar» e «Apagar»; a Web já usa «Apagar» para itens e «Eliminar» só para a conta.
3. **Tokens** (baixo): o Desktop não tem cores literais fora dos tokens (1 branco do botão do interruptor); extensão 0; Web só tinha 3 raios literais em `app.css` (páginas offline/estado). O site tem 6/8/999 px sem token equivalente.
4. **Estados e movimento** (já conformes): hover/active/disabled/focus-visible e `prefers-reduced-motion` presentes na Web e no site; o Desktop respeita `SystemParameters.ClientAreaAnimation` (`MotionPolicy`).

## O que mudou

- Web `icons.js`: novos `key`, `sparkle`, `shield`, `sliders`, `refresh`, `share`, `chat` com os desenhos do Desktop; `Vault.razor` usa `key` (palavras-passe), `sparkle` (gerar), `share` (partilhas), `chat` (avaliar). Testes de cliente atualizados.
- Desktop: `PvIcon.Share`; «Eliminar» → «Apagar» para palavra-passe, nota e pasta (textos, janelas, estado) e testes correspondentes.
- Web `app.css`: raios literais 10/12/16 px → `--pv-radius-compact/control/card`.
- Guia do Design System: nova página de iconografia e terminologia, ligada ao `guia.md`.

## O que fica

- «password» nos emails e na extensão: decisão confirmada (2026-12-12), não alterada; convenção proposta para a interface é «palavra-passe».
- Navegação da extensão: divergência documentada, não alinhada.
- Raios 6/8/999 px e o spinner 0,8 s do site/Web sem token; ícone `Family` do Desktop é histórico; ícone `grid` da Web ficou sem uso.
- Entrada «Backups» do Desktop vs «cópias de segurança» no site: nome curto de navegação mantido.
- Capturas antes/depois: não feitas (Desktop WPF não corre aqui sem sessão interativa).

## Verificação

`dotnet test tests/PocketVault.UnitTests -c Release -m:1`: 2319/2319 numa corrida; noutra, 4 falhas em `DesktopAccountGatewayTests` (AccountGatewayUnavailableException em loopback; reproduz-se de forma estável neste ambiente, sem ficheiros comuns com as alterações; por confirmar em master). Design System `npm test` 30/30 (1 omitido); marketing 101/101; testes de cliente 653/659 — as 6 falhas são `@pocketvault/browser-core` não instalado neste worktree (ambiente).
