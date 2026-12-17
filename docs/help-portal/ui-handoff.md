# Handoff visual para implementação posterior

**Âmbito:** critérios visuais/funcionais para o portal, implementado e publicado. Público: pessoas novas e avançadas que procuram instruções verificáveis. URL ativo `https://help.pocketvault.pt`; DNS e HTTPS verificados em 2026-11-04.

**Estado atualizado (2026-11-04):** a primeira implementação local está em `site/`; este handoff descreve a direção visual e os critérios de aceitação, não a prova de aprovação. Pesquisa, hierarquia, artigo, TOC, responsividade, dark/light e preview estão funcionais. Leitor de ecrã, WCAG formal e contraste medido permanecem pendentes.

## Estrutura

- **Início:** pesquisa destacada, tarefas frequentes, categorias publicadas, versão/estado do conteúdo e aviso conciso de suporte seguro.
- **Navegação global:** P azul oficial e nome PocketVault, idioma, pesquisa; manter ligações para o site principal sem misturar páginas de conta.
- **Desktop:** sidebar esquerda expansível por categoria, conteúdo central com largura de leitura, índice contextual à direita em artigos longos. Breadcrumbs antes do título.
- **Artigo:** título, descrição, categoria, revisão, plataforma/plano/estado quando relevantes; corpo com hierarquia semântica; avisos de disponibilidade/limitação; índice; fontes públicas e relacionados no fim.
- **Tutorial:** pré-requisitos, passos numerados, resultado/validação, resolução de problemas e limitações. Capturas só reais e versionadas; ampliações acionáveis por teclado.
- **Diagramas:** escala legível e alternativa textual. FAQ é conteúdo semântico, sem esconder resposta necessária em interação inacessível.
- **404/vazio/erro:** caminho de regresso, mensagem clara e ligações úteis; nenhum estado deve depender só de cor.
- **Responsivo:** sidebar torna-se navegação acessível; conteúdo sem overflow; tabela pode rolar sem prender o foco.

## Direção visual

Usar a marca oficial P azul, grafite, neutros, tipografia profissional, bom contraste, hierarquia simples e cantos pouco arredondados. Inspiração organizacional Microsoft Learn/Bootstrap, sem copiar layouts, nomes ou assets. Reutilizar tokens da landing só se compatíveis; não importar CSS inteiro sem verificar impacto e CSP.

## Interação e acessibilidade

Teclado, foco visível, skip link, landmarks, headings ordenados, links discerníveis, zoom e contraste WCAG 2.2 AA como objetivo. Pesquisa anuncia resultado sem deslocar foco. Sidebar comunica expanded/collapsed e conserva contexto. Copiar ligação dá feedback acessível. Imagem/diagrama ampliável com Escape/fecho, foco restaurado e scroll sem armadilha. Movimento respeita `prefers-reduced-motion`; sem conteúdo oculto até animação.

## Segurança e aceitação do handoff

Build estático, CSP por origem restritiva, sem JS inline/eval, handlers inline, CDN, HTML não sanitizado ou scripts de terceiros. Markdown deve ser compilado/escapado em build. Sitemap/`llms.txt` contêm apenas artigos publicados. Testar teclado, leitor de ecrã, 320/768/1440 px, zoom, reduced motion, links, 404, CSP e payloads XSS sintéticos antes da release. O acesso a `/admin`, feedback, login e API do cofre não faz parte do portal.
