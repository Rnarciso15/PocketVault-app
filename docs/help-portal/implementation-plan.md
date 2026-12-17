# Plano de implementação do portal

**Estado em 2026-11-04:** o build, UI, validação local, alojamento e primeira publicação estão concluídos. Um artigo introdutório foi publicado; quatro drafts permanecem excluídos. O 404 visual funciona, mas o IIS devolve status 200 com `ExecuteURL`. Detalhes e limitações em `validation-report.md`.

1. **Gate de conteúdo:** escolher versão distribuída de referência e confirmar artigos/tutoriais na UI com fixtures sintéticas; bloquear claims não verificadas.
2. **Spike do build (implementado localmente):** Markdown→HTML estático com `markdown-it`, sem HTML cru, YAML estrito, Mermaid CLI pré-renderizado e CSP IIS dedicada. Pacotes/licenças em `docs/dependencies.md`; compatibilidade IIS ainda requer validação no host.
3. **Pipeline editorial (implementado localmente):** valida front matter, IDs/slugs, fontes, imagens e links; exclui drafts integralmente da saída pública.
4. **UI estática (implementada localmente):** layout do [handoff](ui-handoff.md), navegação metadata-driven, homepage/categorias/artigos, TOC e CSS responsivo local.
5. **Pesquisa e metadados (implementados localmente):** índice local com acentos, canonical, sitemap, robots, `llms.txt`, RDFa e Markdown público; sem telemetry.
6. **Segurança/acessibilidade (validação local parcial):** renderer, SVG, CSP local, pesquisa, diálogo e navegação móvel revistos; leitor de ecrã e host ainda pendentes.
7. **Alojamento:** concluído para MonsterASP `site104835` (`/wwwroot`); confirmar estratégia para manter HTTP 404 e página personalizada.
8. **Release:** primeira publicação autorizada, preparada, implantada e verificada; registo em `validation-report.md`.

Dependências e impacto estão documentados em `docs/dependencies.md`. O site usa scripts Node para geração/preview, sem incluir Vite no pacote isolado. Nenhuma migração, alteração SQL ou CMS é necessária.
