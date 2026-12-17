# Editor de notas Web 2 — plano curto (2026-11-11)

Ramo `feat/markdown-editor-web2-20261111` (a partir de `integration/final-20261110`). Objetivo: aproximar a usabilidade do editor de notas Web de um processador de texto sem mudar o formato guardado (Markdown em texto simples) nem a cifra.

## Decisões (rulings escritos, sem consulta ao proprietário)

1. **O texto continua a ser a única fonte de verdade.** Todas as funcionalidades novas são funções puras `{value, selectionStart, selectionEnd} → {…}` (testáveis em Node) aplicadas por `commit()` da vista ao vivo; cada uma é **um** passo de desfazer.
2. **Colar com formatação** lê `text/html` com um analisador de HTML próprio, tolerante e puro (sem `DOMParser`, sem `innerHTML`, sem DOM): só uma lista de permissão de elementos é convertida para Markdown; tudo o resto é texto ou descartado. Texto simples continua a ser o recurso; Ctrl+Shift+V cola sempre texto simples. Os carateres de Markdown no texto colado **não** são escapados (mostrariam barras invertidas no editor); a segurança não depende disso porque o modelo só aceita ligações http/https/mailto.
3. **Tabelas** GFM desenham-se como grelha (uma `div` por linha com células `span`; os `|` ficam no texto, escondidos). Só são tabela quando: cabeçalho + linha de alinhamento válida + todas as linhas com o mesmo número de colunas (1–12). Caso contrário, texto cru. As operações (linha/coluna, alinhar) reescrevem só as linhas da tabela, em forma normalizada `| a | b |`; uma tabela não tocada mantém-se byte a byte.
4. **Procurar** trabalha sobre o texto *visível* de cada linha (marcadores escondidos excluídos) e mapeia para o texto guardado; o realce usa a CSS Custom Highlight API (sem tocar no DOM). **Substituir** só altera ocorrências contíguas no texto guardado; as que atravessam marcadores são contadas e anunciadas, não substituídas. «Substituir tudo» é um único passo de desfazer.
5. **Imagens** guardam-se como documentos cifrados já existentes (ADR-0036); a nota guarda `![alt](pv-doc:<id>)`. A pré-visualização é desenhada num `<canvas>` a partir de `createImageBitmap` depois de decifrar, para não alargar a CSP (`img-src 'self'` mantém-se; sem URLs `blob:`).
6. **Histórico de versões** toca no armazenamento: ADR próprio primeiro; só se implementa se for aditivo.
7. **Atalhos** comuns ao Desktop: `docs/markdown-editor-shortcuts-2026-11-11.md`. Nenhum atalho usa Ctrl+Alt+letra/dígito novo (AltGr).

## Ordem e entrega

2 → 1 → 5 → 4 → 7 → 8 → 3 → 6, com um commit local temático por funcionalidade. TDD: teste a falhar antes do código; nas invariantes de segurança (sanitização, URLs, escape do HTML exportado) confirma-se por mutação que o teste apanha a regressão.

## Verificação

`node --test ../../tests/client/*.test.js ../../tests/client/*.test.mjs` (base 376), `npm test` em `experiments/PocketVault.WebCryptoProof`, página de ensaio local com dados sintéticos no navegador integrado, medição em 10 000 linhas. Sem SQL Server, sem suites .NET que o usem.
