# Editor de notas do Desktop — painel único com formatação ao vivo (2026-11-18)

Decisão do proprietário (2026-11-17): o editor de notas do Desktop WPF passa a ser **idêntico ou quase igual ao da Web** (painel único com formatação ao vivo), em vez do modelo anterior por blocos (uma `TextBox` por bloco, com sobreposição para os marcadores). Esta página descreve o desenho, o que se reaproveitou, o que ficou de fora e o que foi verificado. Atalhos: `docs/markdown-editor-shortcuts-wpf-2026-11-11.md`.

## Princípios (os mesmos da Web)

1. **O texto Markdown é a única fonte de verdade** (`NotesViewModel.Content`). O formato guardado e o contrato de notas não mudam (nem criptografia, nem formatos). Nunca se reconstrói o texto a partir do que se vê.
2. Uma linha de Markdown = um parágrafo. Os marcadores (`## `, `**`, `](url)`…) ficam esmaecidos na linha com o cursor e desaparecem nas outras; tudo o que não é suportado ou é ambíguo (HTML, setext, código indentado…) é um parágrafo de texto cru.
3. Todas as edições são operações **puras** `(texto, seleção) → MarkdownEdit?` (`PocketVault.Core.Notes`), com um passo no desfazer; a vista só traduz teclas, rato e área de transferência.
4. Só `http`, `https` e `mailto` abrem como ligação (verificado ao desenhar e ao abrir); nada executa HTML nem conteúdo da nota; zero estilos ou scripts remotos.

## Peças

| Camada | Ficheiro | O que faz |
|---|---|---|
| Core | `Notes/LiveMarkdown.cs` | Porta do `markdown-model.js`: linhas classificadas (`LiveLineKind`), cercas de código, nós em linha com intervalos (`LiveInline`), `SafeHref`. |
| Core | `Notes/NoteEditorEngine.cs` | Escrever (incl. «[] » → tarefa), Enter, Tab/Shift+Tab (listas e tabelas), Backspace/Delete (grafemas, palavras, marcadores), colar, mover, duplicar, bloco de código com linguagem, operações de tabela. Reutiliza `MarkdownEditing`, `NoteBlockMoves`, `MarkdownTable`, `NoteHistory`, `NoteFind`, `SmartTypography`. |
| App | `Presentation/NotesViewModel.Editor.cs` | Texto, seleção, histórico, estado da formatação, modo cru/recuo, portas de entrada (`TryType`, `TryEnter`, `TryBackspace`, `TryTab`, `TryPaste`, `TryMove`…), `ApplyEdit` (a única porta por onde o texto muda). |
| App | `Presentation/NotesViewModel.Tools.cs` | Procurar/substituir, diálogo da ligação, zoom, modo de foco, atalhos, tipografia, exportação HTML. |
| App | `Views/LiveMarkdownBox.cs` | `RichTextBox` usada só para desenhar, rolar, mostrar cursor/seleção e expor UI Automation. Reverte qualquer alteração que o WPF faça por conta própria. |
| App | `Views/LiveDocumentRenderer.cs` | Linha → `Paragraph` de `Run`s; tabela de troços (`LineSegment`) entre colunas do texto cru e do que se vê. Cores e tipos de letra só dos tokens `Pv.*`. |
| App | `Views/NotesView.xaml(.cs)` | Mesma barra (grupos, ordem, nomes e dicas) e mesmos textos de estado e de saída que a Web. |

## Paridade com a Web

- Barra: «Formatação em linha», «Estrutura do texto» («Estilo de parágrafo»: Texto, Título 1 a 6), «Ligações e código», «Histórico de edição», «Vista do texto»; rótulos e dicas iguais (`aria-label` ↔ `AutomationProperties.Name`).
- Estado: «Por guardar» / «Sem alterações por guardar». Diálogo de saída: título «Alterações por guardar», «Perdes o que escreveste. Continuar?», botão «Continuar».
- Atalhos: ver o contrato; títulos em Ctrl+Shift+1–6 (nunca Ctrl+Alt), Alt+Shift+M, Ctrl+Enter, Ctrl+/ (tecla física «-» no teclado PT).
- Imagens ficam fora do âmbito: o botão «Inserir imagem» está desativado com a explicação como dica e descrição (a Web faz o mesmo num cofre local).

## Diferenças que restam (assumidas)

- Sem **IME** (chinês, japonês…): a caixa recebe texto confirmado (inclui teclas mortas do teclado PT), não composição.
- **Corretor ortográfico** desligado: aplicar uma sugestão alteraria o documento fora do texto Markdown.
- A procura realça só a ocorrência atual (seleção), não todas as ocorrências como a Web.
- Notas com mais de 3000 linhas ficam em Markdown cru (aviso igual ao da Web); o WPF não desenha milhares de parágrafos com a fluidez do browser.
- Tabelas inativas desenham-se com letra monoespaçada e carateres de caixa (`│ ├ ┼ ─`), não como uma grelha de células.
- A cópia de um bloco de código (botão «Copiar» por bloco do modelo antigo) deixou de existir; o texto copia-se com a seleção.

## Acessibilidade

`AutomationProperties.Name` «Texto da nota» e `HelpText` no editor (UIA `Document`, com `TextPattern`); estado, contagem e feedback em regiões «polite»; uma região só para leitores de ecrã (`LiveRegion`) para resultados da procura, «Movido para cima» e zoom, sem espaço visual; Esc sai do texto para a barra; botões de formatação são `ToggleButton` (estado premido = formato sob o cursor); foco visível `Pv.FocusVisual.Inset`; movimento só pelos tokens/`MotionPolicy`. Contraste dos marcadores esmaecidos: `Pv.Text3` sobre o fundo.

## Verificação (2026-11-18)

Ver `docs/current-status.md` e `docs/academic/development-diary.md` (DEV-2026-072) para os comandos e resultados. Resumo: testes puros (`LiveMarkdownTests`, `NoteEditorEngineTests`), de view model (`NotesEditorTests`) e de vista WPF (`NotesEditorViewTests`); corrida da app real (build Release, perfil descartável, UI Automation + mensagens de teclado) com a sessão Windows bloqueada, pelo que não houve teclado/rato reais nem comparação lado a lado com a Web no browser.
