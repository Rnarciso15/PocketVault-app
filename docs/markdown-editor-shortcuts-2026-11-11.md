# Contrato de atalhos do editor de notas — Web (2026-11-11)

Ficheiro da faixa **Web** (o Desktop WPF tem o seu equivalente; não editar o mesmo ficheiro). Fonte de verdade no código: `src/PocketVault.Web/Client/ui/markdown-shortcuts.js` (alimenta o diálogo Ctrl+/) e `shortcutFor` em `Client/security/markdown-note-editor.js`; o teste `tests/client/markdown-extras.test.js` confirma que cada entrada é reconhecida.

## Contrato comum Web ↔ Desktop

| Atalho | Ação |
|---|---|
| Ctrl+F | Procurar (painel com contagem «3 de 12») |
| Ctrl+H | Substituir |
| F3 / Shift+F3 | Ocorrência seguinte / anterior |
| Alt+Shift+↑ / ↓ | Mover a linha, o item de lista (com subitens) ou o bloco |
| Ctrl+Shift+D | Duplicar a(s) linha(s) |
| Ctrl+K | Inserir ou editar ligação (diálogo texto + URL) |
| Ctrl+/ | Mapa de atalhos |
| Ctrl+Shift+V | Colar como texto simples |

No Mac, Cmd faz de Ctrl. **Nenhum atalho usa Ctrl+Alt (decisão de 2026-11-17: títulos só em Ctrl+Shift+1–6):** AltGr é Ctrl+Alt e escreve carateres no teclado português (AltGr+2 = «@», AltGr+3 = «£», AltGr+E = «€»).

**Ctrl+/ no teclado PT:** «/» é Shift+7, e Ctrl+Shift+7 é «lista numerada». O editor reconhece a **tecla física** (`event.code === "Slash"`), que no teclado PT é a tecla «-» à esquerda do Shift direito: Ctrl+- abre o mapa. Ctrl+Minus (a tecla «-» do teclado numérico/zona US) continua a ser o zoom do browser.

## Restantes atalhos da Web

| Atalho | Ação |
|---|---|
| Ctrl+B / Ctrl+I / Ctrl+E | Negrito / itálico / código em linha |
| Ctrl+Shift+X | Riscado |
| Ctrl+Shift+1 a 6 | Título 1 a 6 (igual ao Desktop); «Texto» no menu «Estilo de parágrafo» volta ao parágrafo |
| Ctrl+Shift+7 / 8 / 9 | Lista numerada / com pontos / de tarefas |
| Ctrl+Shift+. | Citação |
| Ctrl+Enter | Marcar/desmarcar tarefa |
| Tab / Shift+Tab | Indentar lista; célula seguinte/anterior numa tabela (Tab na última célula acrescenta linha); fora disso o foco sai |
| Enter numa tabela | Mesma coluna na linha seguinte; na última linha sai da tabela |
| Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z | Anular / refazer |
| Ctrl+roda do rato | Ampliar/reduzir o texto (preferência local) |
| Alt+Shift+M | Ver Markdown (texto cru) |
| Esc | Fecha painel/diálogo; no editor volta à barra de formatação |
| Ctrl+S | Guardar |

Em modo «Ver Markdown» (texto cru) o Ctrl+F fica para o browser.
