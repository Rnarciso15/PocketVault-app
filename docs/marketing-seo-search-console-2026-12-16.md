# SEO do site público e Google Search Console (2026-12-16)

Não é possível garantir o topo dos resultados: o Google decide a posição. O que o projeto controla é o site estar **rastreável, sem contradições e com dados estruturados corretos**, e o Search Console mostrar a indexação e as pesquisas reais. Nada foi publicado nem submetido.

## O que já está no código (`marketing/`)
- Título, descrição, `canonical`, `hreflang` PT/EN recíproco e Open Graph nas páginas indexáveis; `robots.txt` com o `Sitemap`; `sitemap.xml` só com páginas indexáveis (guia, confiança e instalação da extensão são `noindex` de propósito).
- Novo: `og:site_name`, dimensões da imagem, cartões Twitter (`summary`) e **JSON-LD** (`WebSite` + `SoftwareApplication`, gratuito, Windows) nas duas páginas iniciais. Sem avaliações, classificações, ligação de descarga nem licença: só o que o produto prova hoje.
- `marketing/tests/seo.test.cjs` (6 testes) protege: título/descrição/canónico, sitemap = páginas indexáveis, hreflang recíproco, robots, Open Graph e JSON-LD válidos sem alegações a mais, `noindex` das páginas movidas. A suite do marketing: 111/111.

## Passos do proprietário (não feitos)
1. **Publicar** o site em `https://pocketvault.pt/` (a publicação não foi autorizada nem feita).
2. Em <https://search.google.com/search-console>: **Adicionar propriedade → Domínio** `pocketvault.pt` e verificar por **registo DNS TXT** (cobre `www`, `help` e subdomínios). Alternativa sem DNS: propriedade «Prefixo do URL» com a meta tag fornecida pelo Google (diz-me o código e eu acrescento-a às duas páginas iniciais).
3. **Sitemaps → submeter** `https://pocketvault.pt/sitemap.xml`.
4. **Inspeção de URL** → «Pedir indexação» da página inicial PT e EN.
5. Repetir para `help.pocketvault.pt` (Centro de Ajuda) como propriedade própria; as cópias em `marketing/guide` e `marketing/trust` são `noindex` e apontam o canónico para lá.
6. Passadas 2–4 semanas: relatórios *Desempenho*, *Páginas* (indexação) e *Experiência* (Core Web Vitals).

## O que mais ajuda a subir (fora do código)
Conteúdo útil e específico (guias, comparações honestas), ligações de sites relevantes (GitHub, Microsoft Store quando existir, artigos), velocidade (Lighthouse), e a ficha da Microsoft Store apontar para o site. A marca «PocketVault» tem concorrência de nomes parecidos: convém procurar também por termos como «gestor de palavras-passe gratuito Windows».

## Limitações
Lighthouse e Core Web Vitals **não foram medidos** nesta sessão; o JSON-LD não foi validado com o *Rich Results Test* (só com JSON válido e testes locais); a Microsoft Store ainda não tem a listagem confirmada, por isso o JSON-LD não declara ligação de descarga.
