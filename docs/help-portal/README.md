# Centro de Ajuda PocketVault

> **Observação pública — 2026-11-13:** `https://help.pocketvault.pt/` respondeu HTTP 200 com título «Início · Ajuda PocketVault» e um elemento `<article>` na leitura efetuada nesta data. A publicação contém apenas o artigo introdutório; categorias locais de Cofre local/Segurança continuam sem artigos publicados. Os rascunhos 0013–0026 e cinco tutoriais permanecem drafts com pontos por confirmar na aplicação. Esta observação não autoriza promoção/publicação nem valida conteúdo numa instalação.

> **Candidata local recuperada e atualizada — 2026-11-08:** pesquisa móvel/concorrente corrigida, dois guias conceptuais PT/EN e LinkedIn original. Node 13/13 (incluindo integridade LF); build com validação oficial de release; oito viewports e quatro artigos ensaiados em Chromium. [Resultados e limites atuais](../modernizacao-integral-execucao-2026-11-07.md#help-center--integração-e-primeira-melhoria-2026-11-08). O relato anterior abaixo é histórico e não valida publicação.
Fonte Markdown/YAML e gerador estático do site independente `help.pocketvault.pt`. Esta worktree acrescenta suporte PT-PT/EN e o histórico de versões; **não foi publicada no alojamento**. A observação anterior do host, de 2026-11-04, só confirmou a versão PT na raiz e não comprova que a nova navegação já esteja live.

## Fonte de verdade

- [Catálogo único de releases](../releases/catalog.yml) e [processo/rollback](../releases/process.md).
- [Arquitetura e limites](architecture.md), [contrato dos artigos](article-schema.md) e [regras editoriais](editorial-guidelines.md).
- [Inventário de funcionalidades e evidência](feature-inventory.md) e [segurança](security-requirements.md).
- Plano de governação e consolidação, [validação](validation-report.md) e [ponto de retoma](progress.md).
- [Comandos locais](site/README.md).

## Estado do conteúdo

> Fotografia histórica de 2026-11-04: o artigo publicado existente era Desktop `0.5.3-beta.1`; quatro artigos PT-PT estavam em draft. A observação pública e o estado editorial mais recente estão no aditamento de 2026-11-13 acima e em [`progress.md`](progress.md).

## Rotas e segurança

O portal gera rotas canónicas permanentes `/pt-PT/` e `/en/`; URLs PT sem prefixo permanecem aliases canónicos para preservar links existentes. Pesquisa e assets são locais. O seletor só liga a tradução existente e anuncia quando falta; páginas, scripts e estilos usam a CSP restritiva do host. O endpoint pré-existente `/release-manifest.json` é preservado com SHA-256 de cada ficheiro; um manifesto `candidate` ainda requer revisão/estado publicado antes de deployment. Preview é local, inclui drafts com `noindex` e nunca deve ser enviado ao alojamento.

## Build

Na pasta `site/`, usa `npm ci --ignore-scripts`, `npm test`, `npm run validate:releases`, `npm run build` e `npm run build:preview`. Produção valida tag/data/prerelease/digests contra GitHub Releases e precisa de rede; o preview não valida a API. A instalação de Chrome é explícita. Não há CMS, base de dados, runtime Node no host ou alteração ao cofre Web.

Os artigos usam LF por política Git local ao portal (content/**/*.md); os hashes das traduções dependem dos bytes exatos da fonte. Após editar a fonte PT, rever a tradução e atualizar o digest. O teste de integridade recusa CRLF nas fontes. Validação atual: 13 testes; ver relatório canónico para as candidatas anteriores de 12 testes.
