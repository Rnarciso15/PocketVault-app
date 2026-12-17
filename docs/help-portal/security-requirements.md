# Requisitos de segurança

O portal é público e só apresenta artigos aprovados. Separar origem/pacote do portal das APIs autenticadas e do `/admin`; não fornecer caminhos de acesso a dados privados.

- HTTPS obrigatório, redirecionamento HTTP→HTTPS e HSTS apenas quando confirmado no host/subdomínio.
- Host allowlist no edge/host; DNS, certificado e cabeçalhos do fornecedor permanecem por verificar. Não confiar só no middleware do ASP.NET Core nem só em CSP meta.
- CSP mínima para estático: `default-src 'none'`; `script-src 'self'`; `style-src 'self'`; `img-src 'self'`; `font-src 'self'` apenas se assets locais; `connect-src 'self'` apenas para pesquisa/recursos necessários; `object-src 'none'`; `base-uri 'none'`; `form-action 'none'`; `frame-ancestors 'none'`. Nonce/hash só se tecnicamente necessário; não adicionar `unsafe-inline`/`unsafe-eval`.
- Usar links externos com protocolo explícito e `rel="noopener noreferrer"` quando abrir nova janela. Sem scripts remotos, fontes remotas ou embeds de terceiros por omissão.
- Markdown autoral sem HTML cru. Renderer deve escapar texto, sanitizar links/imagens, recusar `javascript:`, data URLs executáveis e handlers. Mermaid pré-renderizado, sanitizado e testado; preferir SVG externo validado, não SVG inline arbitrário.
- Conteúdo público não aceita uploads, comentários, execução, templates dinâmicos nem entrada de visitante. Search index é artefacto local com allowlist de artigos publicados.
- Sem CSRF necessário para leitura estática; qualquer ligação futura ao formulário existente deve manter antiforgery, rate limiting, autorização e fronteira de feedback ADR-0059, sem expor dados via conteúdo/cache.
- Erros públicos genéricos; sem stack trace, caminho local ou nome de ficheiro interno. Cache imutável apenas em assets hashados; HTML/índices revalidáveis. Evitar cache de páginas de feedback/conta.
- Controlar dependências, licenças, advisories, scripts/hooks, bundle e publicação. As dependências do build local e o impacto estão registados em `docs/dependencies.md`.
- SEO só indexa artigos `published`; `draft` excluído do build, sitemap, canonical, `llms.txt` e pesquisa. `robots.txt` não é controlo de acesso.
- Revalidar host headers, CSP de resposta, MIME, cache, XSS com corpus de payload sintético e dependências antes de publicar.

No checkout, `SecurityHeadersExtensions` aplica CSP por grupos de rotas ASP.NET e `MarketingPageEndpoints` serve páginas/ficheiros; a política efetiva do futuro subdomínio não foi observada. A documentação existente também reporta auditoria de segurança do produto não apta para dados reais; o Help não altera esse parecer.

## Implementação local (2026-11-04)

O HTML usa scripts/estilos externos locais; o renderer desativa HTML cru, rejeita protocolos executáveis e permite imagens apenas de uma allowlist local. Mermaid é build-time, strict, SVG externo e verificado para script, `foreignObject`, handlers e referências externas. A política em `web.config` e respostas do host é `default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'`. MonsterASP/IIS e HTTPS foram verificados em 2026-11-04; rota inexistente mostra HTML de erro com status 200 por `ExecuteURL`. O Help não altera o parecer de segurança do produto.
