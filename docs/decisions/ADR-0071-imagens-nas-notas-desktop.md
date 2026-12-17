# ADR-0071 — Imagens nas notas do Desktop como documentos cifrados (proposta)

Estado: **proposto** em 2026-11-11 (faixa «Desktop 2»). **Parcialmente preparado; inserção não implementada.** O número pode mudar na integração.

## Decisão proposta

- **A nota guarda só uma referência estável** em Markdown: `![texto alternativo](pv-doc:<id do documento>)`. O formato da nota não muda (continua Markdown em texto simples); a referência é texto.
- **A imagem vive como documento do cofre** (os `.pvdoc` já cifrados, ADR-0036/ADR-0028), sem formato novo nem criptografia nova. Entra assim nos backups completos, que já incluem documentos, e respeita os direitos de documentos da licença (Lifetime Local, Fase 3B).
- **Tipos e limite:** PNG, JPEG, WebP e GIF, verificados pelos bytes iniciais (não pela extensão), até **5 MB** por imagem (proposta; uma imagem maior é recusada com mensagem).
- **Privacidade:** EXIF/metadados removidos antes de cifrar (JPEG: segmentos APP1/APP13 e comentários; PNG: `tEXt`/`iTXt`/`zTXt`/`eXIf`; WebP: `EXIF`/`XMP`). O nome original não é guardado em claro nem registado em logs; o documento recebe um nome genérico («Imagem da nota»).
- **Pré-visualização** só depois de decifrar localmente, em memória (`BitmapImage` a partir de `MemoryStream`, `CacheOption=OnLoad`, sem ficheiros temporários), sem pedidos externos.
- **Texto alternativo** por omissão «Imagem», editável.
- **Exportação HTML:** imagens só como `data:` e só depois de confirmação explícita (já implementado: `NoteHtmlExport` + `HtmlImageResolver`, que fica por ligar ao serviço de documentos).

## O que ficou feito nesta faixa

- `NoteHtmlExport` reconhece `pv-doc:` e embute imagens só por um resolvedor explícito, só com tipos de imagem aceites; sem ele escreve o texto alternativo.
- O colar HTML **descarta** `<img>` (nunca pede o endereço).

## O que falta (ponto de retoma)

1. `NoteImageSanitizer` (Core, puro): validação por assinatura, limite, remoção de metadados — testes com imagens sintéticas mínimas geradas no teste (RED primeiro).
2. Caso de uso na Application que cria o documento pelo `DocumentService` existente com o nome genérico e devolve o id; verificação de direitos pela regra existente.
3. UI: botão «Imagem» e colar de imagem da área de transferência (`Clipboard.GetImage` → PNG em memória) chamando o caso de uso; inserir `![Imagem](pv-doc:id)` como um passo do desfazer.
4. Vista: bloco de imagem que decifra em memória para pré-visualizar; ligar `NotesViewModel.HtmlImageResolver`.
5. Atualizar `docs/vault-format.md` (só referência; nenhum formato novo) e o artigo de ajuda.

## Adenda de 2026-11-12 (revisão final T9): o código das imagens nas notas **Web** já está integrado

Esta ADR descreve o **Desktop** e continua correta nesse âmbito: não existe `NoteImageSanitizer` no código e a inserção de imagens no Desktop **não está implementada** (`NoteHtmlExport` reconhece `pv-doc:`, mas o resolvedor fica por ligar). Quanto à **Web**, o código das imagens nas notas **está integrado** na base atual: commit `eb9862b8` («imagens cifradas como documentos, com referência estável na nota», 2026-11-11 17:34 UTC, antes do plano de congelamento das 23:10 UTC), com `src/PocketVault.Web/Client/ui/markdown-images.js`, `Client/security/markdown-note-editor.js` (bloco de imagem `![texto](pv-doc:<id>)`) e `Client/security/vault-page.js`, que liga `imageStore` (guarda e lê a imagem como documento cifrado). Isto contradiz a afirmação do [plano do RC](../release-candidate-plan-2026-11-11.md), secção 3, de que as imagens nas notas ficam «fora do RC».

**Decisão do proprietário pendente:** manter as imagens das notas Web no RC, ou desligá-las atrás de uma flag até depois do beta. Esta adenda **não decide**: regista só que o código foi integrado antes do congelamento. Esta adenda não traz evidência de ensaio humano em browser real do fluxo (tipos, limites e metadados das imagens no cliente Web); manter as imagens no RC exigiria esse ensaio na matriz do plano do RC.

**Decisão do proprietário (2026-11-12): manter as imagens das notas Web ativas no RC.** O Desktop continua por implementar (pós-RC); o histórico de versões das notas e o resto do ADR mantêm-se como proposta.
