# Landing PocketVault

HTML estático PT/EN, tema grafite permanente e módulos JavaScript pequenos. A fonte vive aqui; o pacote de distribuição é `dist/`, produzido por Vite. Não publicar a pasta de fontes nem `node_modules`.

```powershell
npm ci --ignore-scripts
npm run build
$env:MARKETING_BUILD_TEST='1'
npm test
npm run preview
```

Preview em `http://127.0.0.1:4173/`, com CSP e cache equivalentes aos recursos da landing. Para trabalho contínuo, executar `npm run dev` noutro terminal: recompila em watch; atualizar o preview no browser. Não usa HMR, WebSocket ou estilos inline, para preservar `connect-src 'none'` e `style-src 'self'`.

O build produz duas entradas (`/` e `/en/`), CSS/JS minificados e recursos com hash. Não tem framework ou biblioteca de animação no runtime. As capturas WebP são variantes sintéticas de 720/1440 px; os PNG completos mantêm-se para ampliação. O P azul foi redimensionado para WebP de 96 px, sem alterar a marca. Variantes produzidas com Sharp já disponível nas ferramentas, sem adicionar essa dependência ao projeto: capturas lossless, ícone quality 95/alpha 100. Os originais permanecem em `assets/`.

Recursos com hash: `public, max-age=31536000, immutable`; HTML, robots, sitemap e URLs estáveis: `no-cache` (permite guardar e revalidar). O `web.config` gerado configura o site estático IIS. No host ASP.NET Core, o projeto Web empacota apenas os ficheiros de `dist` necessários e aplica os cabeçalhos no middleware de recursos públicos, sem substituir o `web.config` do host. `MarketingBuild=false` só permite reutilizar um dist previamente gerado; não deve ocultar um build em falta.

O build também produz alternativas `.br`/`.gz`. O servidor precisa de negociação correta de `Content-Encoding`/`Vary` para as usar; a simples existência dos sidecars não ativa compressão. Estes sidecars não são copiados pelo pacote ASP.NET, que conserva a compressão existente do host.

Movimento limitado a entradas uma vez e feedback dos controlos. O conteúdo do topo nunca fica oculto à espera de animação. A preferência de reduzir movimento, incluindo uma alteração durante a visita, mostra todo o conteúdo. Não há carrossel, parallax ou ciclos decorativos.

`robots.txt` é texto público válido. Lighthouse/CDP pode recusar a leitura a partir do contexto da página devido a `connect-src 'none'`; não abrir essa diretiva para melhorar uma pontuação. Confirmar a resposta HTTP e os crawlers independentemente. Evidência e limites em [landing-vite-performance-2026-10-23.md](../docs/landing-vite-performance-2026-10-23.md).

A landing usa ilustrações SVG próprias; capturas ficam apenas no guia. Os links de ajuda usam index.html explícito para compatibilidade com o host anterior. Formulários verificam a disponibilidade da API antes de convidar ao envio. Publicar só dist público no diretório de marketing, sem substituir o web.config ASP.NET. [Evidência de 2026-10-28](../docs/landing-grafite-2026-10-28.md).

## Versão académica — 2026-11-16

A fonte PT/EN apresenta a distribuição académica em preparação, sem ligação para o instalador beta histórico. O botão de descarga fica desativado e `downloads/web.config` responde 404 no URL do EXE até existir artefacto académico validado. A release histórica não é apagada nem renomeada. O site não apresenta planos, preços, subscrições nem Família (decisão de 2026-12-02): descreve funcionalidades e o seu estado (disponível, em validação, planeada) e inclui uma única ligação externa a `https://buymeacoffee.com/pocketvault` (`rel="noopener noreferrer"`, sem scripts nem widgets). Registo e serviços não são anunciados como disponíveis. Domínios confirmados: `pocketvault.pt` para o site público e `help.pocketvault.pt` para o Help Center. DNS resolve ambos; HTTPS GET devolveu 200 nos dois em 2026-11-16. O canonical servido pela raiz ainda aponta a `pocketvault.org`; o Help já usa `help.pocketvault.pt`. Canonicals do código local foram alinhados, sem deploy.
