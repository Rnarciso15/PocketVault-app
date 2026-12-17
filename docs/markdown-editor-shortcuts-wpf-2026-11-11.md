# Editor de notas — contrato de atalhos (Desktop; revisto em 2026-11-18)

Fonte de verdade no código: `NoteShortcuts.All` (formatação) e `NoteShortcuts.Commands` (comandos), em `src/PocketVault.App/Presentation/NoteShortcuts.cs`. O mapa que **Ctrl+/** mostra é `NoteShortcuts.Map` e tem **exatamente as mesmas linhas e palavras** que o da Web (`src/PocketVault.Web/Client/ui/markdown-shortcuts.js`); o teste `TheShortcutContractMatchesTheWebOneExactly` compara os dois ficheiros e falha se divergirem. O Desktop e a Web partilham o desenho do editor (painel único, formatação ao vivo, Markdown como única fonte de verdade): ver `docs/markdown-editor-desktop-single-pane-2026-11-18.md`.

## Contrato comum Desktop ↔ Web

| Atalho | Ação | Notas do Desktop |
|---|---|---|
| Ctrl+B / Ctrl+I / Ctrl+E | Negrito / itálico / código em linha | Alternam sobre a seleção ou a palavra sob o cursor. |
| Ctrl+Shift+X | Riscado | |
| Ctrl+Shift+1 a 6 | Título 1 a 6 | **Nunca Ctrl+Alt** (AltGr no teclado português). «Texto» no seletor «Estilo de parágrafo» volta ao parágrafo. |
| Ctrl+Shift+7 / 8 / 9 | Lista numerada / com pontos / de tarefas | |
| Ctrl+Shift+. | Citação | Ctrl+Shift+Q continua a funcionar no Desktop (apelido antigo, fora do mapa). Ctrl+Shift+E insere um bloco de código. |
| Ctrl+Enter | Marcar ou desmarcar a tarefa | A janela deixa passar Ctrl+Enter dentro das notas. |
| Ctrl+K | Inserir ou editar ligação | Diálogo com texto + endereço validado (só http, https, mailto). |
| Ctrl+F / Ctrl+H | Procurar / substituir | A janela deixa passar Ctrl+F dentro das notas. |
| F3 / Shift+F3 | Ocorrência seguinte / anterior | Só com o painel aberto. |
| Alt+Shift+↑ / ↓ | Mover linha, item (com subitens) ou bloco | Renumera listas numeradas. |
| Ctrl+Shift+D | Duplicar a linha ou o bloco | |
| Ctrl+Shift+V | Colar como texto simples | Sem conversão nenhuma (nem ligação automática). |
| Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z | Anular / refazer | Histórico da nota (por palavra), não o da caixa do WPF. |
| Alt+Shift+M | Ver Markdown (texto cru) | Também na caixa de Markdown cru. |
| Tab / Shift+Tab | Indentar lista; célula seguinte/anterior numa tabela | Só se captura onde faz algo; fora disso o foco sai. Tab na última célula acrescenta uma linha. |
| Enter numa tabela | Mesma coluna na linha seguinte | Na última linha sai da tabela. |
| Ctrl+roda do rato | Ampliar/reduzir o texto | Preferência local. |
| Esc | Fecha painel/diálogo; no texto volta à barra de formatação | Saída do editor sem rato nem Tab (WCAG 2.1.2). |
| Ctrl+S | Guardar | |
| Ctrl+/ | Mapa de atalhos | Ver abaixo. |

## Ctrl+/ no teclado português

«/» é Shift+7 e Ctrl+Shift+7 é «lista numerada». Como na Web, o Desktop abre o mapa pela **tecla física** de «/»: no teclado PT é a tecla «-» à esquerda do Shift direito (`Key.OemMinus` com Ctrl). Em disposições onde «/» é uma tecla direta (`Key.OemQuestion`, ou `Key.Divide` no teclado numérico) também funciona. Ctrl+Shift+. (citação) é `Key.OemPeriod`.

## AltGr e o único uso de Alt

AltGr é Ctrl+Alt num teclado português; por isso nenhum atalho usa Ctrl+Alt. **Alt+Shift** é o único uso de Alt (setas ↑/↓ e M): as setas não escrevem carateres em nenhuma disposição e Alt+Shift não é AltGr. O teste `HeadingsUseCtrlShiftDigitsAndNothingUsesCtrlAltBecauseThatIsAltGr` cobre as duas listas e só admite Alt com Shift e com essas três teclas.

## O que mudou em 2026-11-18

- Ctrl+M («Tab move o foco») deixou de existir: o Tab já só é capturado em listas e tabelas e Esc leva o foco à barra.
- Alt+Shift+M, Ctrl+Enter e Ctrl+Shift+. passaram a existir no Desktop; o mapa deixou de ter linhas só do Desktop.
- Ctrl+Z/Ctrl+Y no texto vivo e Ctrl+Shift+Z passaram a ser comandos explícitos de `NoteShortcuts.Commands`.
- Na caixa de Markdown cru só ficam Alt+Shift+M, Ctrl+/, Ctrl+Shift+V e o comportamento nativo da caixa; as formatações por atalho (que antes também corriam no cru) são, como na Web, só do modo ao vivo.
