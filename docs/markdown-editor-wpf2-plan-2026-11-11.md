# Editor de notas «à Word» — Desktop 2 (-wpf2): desenho curto, plano e ponto de retoma

Ramo `feat/markdown-editor-wpf2-20261111` (a partir de `integration/final-20261110`), worktree `PocketVault-MdEditor-Wpf2`. Sem push.

## Rulings (decididos sem perguntar, como pedido)

1. **Continuar o editor por blocos** (decisão da faixa -wpf); nada passa a RichTextBox. Operações que mexem em vários blocos calculam o texto novo com regras puras em `Core/Notes` e refazem os blocos (um passo do desfazer).
2. **Colar formatado:** HTML primeiro (mais estrutura), depois RTF, depois texto simples. Documento intermédio + um só escritor de Markdown; lista de permissão; `<img>` descartadas sem pedido; ligações só http/https/mailto. Limites: HTML 2 000 000 caracteres, RTF 8 000 000, profundidade 128/256. Marcadores aninhados seguem CommonMark (`**um *dois***`); o leitor interno só desenha um nível (limitação anterior).
3. **Tabelas:** só GFM **bem formada** vira grelha (todas as linhas com `|`, separadores válidos, mesmo nº de colunas no cabeçalho e separador); o resto fica texto cru. Ao editar, escreve-se a forma canónica `| a | b |`; sem edição, o texto fica byte a byte. O cabeçalho e a última coluna nunca se apagam. Uma tabela que só passa a válida depois de escrita vira grelha ao reabrir a nota.
4. **Procurar** no texto editável de cada bloco: marcadores de bloco nunca são encontrados nem substituídos; marcadores em linha sim (como no texto cru). Realce exato por adorno nas caixas visíveis; num bloco desenhado (marcadores escondidos) ou numa tabela o bloco inteiro é realçado. O foco fica na caixa de procura enquanto se navega; Esc devolve-o à ocorrência atual, selecionada.
5. **Mover:** item de lista com subitens e só entre irmãos (não sai do pai); outros blocos trocam com a unidade vizinha (lista ou citação inteiras), linhas em branco ficam; se duas unidades ficarem coladas mete-se uma linha em branco (evita título por sublinhado/continuação de lista). Renumeração só na lista mexida, a partir do menor número escrito.
6. **Duplicar:** linha em parágrafos de várias linhas e código; bloco nos outros (com linha em branco entre parágrafos).
7. **Tipografia:** desligada por omissão; « » para aspas (pt-PT), ’ apóstrofo, «--» → – e «–-» → —; nunca no início de linha, em código em linha nem em blocos de código.
8. **Zoom** 80–200 % em passos de 10 %; preferência local não sensível em `%LOCALAPPDATA%\PocketVault\config\note-editor.json` (via `AppDataVaultPaths`).
9. **Modo de foco** esconde a navegação lateral (só na página das notas) e a lista de notas; mantém a barra.
10. **HTML:** estático, CSP no ficheiro (`default-src 'none'; img-src data:; style-src 'unsafe-inline'`), sem scripts, escape total; mesmo aviso «em claro» e mesmo «Escolher destino».
11. **Imagens e histórico:** ADR-0071 e ADR-0070 (propostas); não implementados.

## Estado por funcionalidade

| # | Funcionalidade | Estado |
|---|---|---|
| 2 | Colar com formatação + Ctrl+Shift+V | feito |
| 1 | Tabelas editáveis | feito (colunas de largura igual; tabela criada a escrever só vira grelha ao reabrir) |
| 5 | Procurar e substituir | feito |
| 4 | Mover / duplicar / arrastar | feito (arrastar só com rato; teclado = Alt+Shift+setas) |
| 7 | Extras (mapa, ligação, tipografia, H4–H6, zoom, foco) | feito |
| 8 | Exportar HTML | feito (imagens por ligar) |
| 3 | Imagens | não feito — desenho em ADR-0071 |
| 6 | Histórico de versões | não feito — ADR-0070 com testes de contrato descritos |

## Ponto de retoma

1. ADR-0071, passos 1–5 (sanitizador de imagens no Core com RED primeiro → caso de uso sobre `DocumentService` → botão/colar → bloco de imagem decifrado em memória → `HtmlImageResolver`).
2. ADR-0070 depois de aceite: propósito `VaultNoteVersion`, tabela aditiva `note_versions`, testes com cofre sintético antigo, `vault-format.md`.
3. Melhorias conhecidas: larguras de coluna proporcionais ao conteúdo; reavaliar a grelha quando um parágrafo passa a tabela válida sem reabrir; leitor interno com marcadores aninhados.
