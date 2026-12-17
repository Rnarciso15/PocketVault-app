# Capturas, diagramas e media

- Usar screenshots reais de build identificado, obtidos em perfil/VM descartável e com cofre totalmente sintético. As capturas atuais em `marketing/assets/showcase/` são referências de demonstração, não provam a UI de uma versão futura.
- Não criar mockups que pareçam capturas funcionais. Marcar ilustrações como diagramas; ocultar visualmente não chega para anonimizar ficheiros subjacentes.
- Convenção: `desktop-<area>-<versao>-pt-PT-<largura>.webp`; manter original lossless na fonte privada de media apenas se não houver conteúdo pessoal. Registar build, plataforma, data de captura, descrição alternativa e aprovação.
- Remover metadados EXIF; rever pixels/texto antes de adicionar. Nunca capturar passwords, emails reais, QR de inscrição, tokens, TOTP, clipboard ou códigos de recuperação.
- WebP para screenshots responsivos; PNG apenas quando texto/contorno exija lossless. Dimensão-base ajustada ao componente e variantes; não aumentar artificialmente baixa resolução.
- Alt descreve tarefa e estado, não repete legenda. Captura decorativa usa alt vazio. Diagramas incluem equivalente textual no artigo.
- Mermaid em `.mmd` sob `diagrams/`; verificar sintaxe no pipeline futuro e pré-renderizar para artefacto público. Não renderizar texto vindo de utilizadores.
- Até existir ambiente de captura reproduzível e release identificada, reutilização das imagens existentes precisa de confirmação da versão; novas capturas ficam como tarefa pendente.

## Pipeline de capturas e vídeos (2026-11-24)

- **Onde vive:** `docs/help-portal/media/` com `manifest.json` (lista autorizada gerada por `site/scripts/build-media-manifest.mjs`). O build só aceita imagens e vídeos que estejam no manifesto (mais as capturas antigas do Guia e do showcase). Cada imagem declara origem, data e `synthetic: true`.
- **Desktop (WPF):** `site/scripts/prepare-desktop-media.mjs` converte renders reais dos testes de UI (`POCKETVAULT_TEST_RENDER_DIR`) para WebP e monta «sequências» legendadas. **Uma sequência não é uma gravação da aplicação a funcionar**: o artigo e a legenda dizem-no (`videoSequenceNote`). Nunca usar renders que mostrem caminhos reais (o de Backups mostra o perfil do Windows: usar a captura já corrigida do Guia).
- **Web:** `site/scripts/capture-web-media.mjs` grava `/vault-demo` com Puppeteer, FFmpeg e fotogramas com um cursor desenhado. O modo `registration` precisa de um servidor local ligado a uma base SQL Server **descartável** e a chaves Stripe **falsas**; nunca se usam segredos, bases ou chaves do proprietário (os segredos de desenvolvimento são anulados por variáveis de ambiente) e a base é apagada no fim. A confirmação do email, que a gravação não pode fazer, é feita diretamente nessa base e a legenda diz que o email real não foi enviado.
- **Formato:** vídeos curtos (5 a 60 s), sem áudio, WebM (VP9) e MP4 (H.264), cada um abaixo de 1 MB, com poster WebP, legendas WebVTT pt-PT e en, `controls`, `preload="none"`, sem `autoplay` nem `loop` (respeita `prefers-reduced-motion`) e transcrição `<details>` gerada a partir da legenda. Imagens WebP sem metadados, abaixo de 150 kB, com `alt` descritivo (≥ 30 carateres), largura e altura (do manifesto) e `loading="lazy"`.
- **CSP:** o `web.config` gerado e o servidor de pré-visualização acrescentam **só** `media-src 'self'` (mais o MIME de `.webm`, `.mp4`, `.vtt`); nada de origens externas.
- **FFmpeg e Chrome** são ferramentas locais da máquina que gera os media, não dependências do repositório; o Puppeteer já era `devDependency` da Ajuda.
- **Traduções:** depois de rever o PT, correr `site/scripts/update-translation-digests.mjs` (o teste `media.test.mjs` falha se um digest estiver desatualizado).

## Preview local (2026-11-04)

A captura do ecrã de criação com campos vazios reutiliza `marketing/assets/showcase/desktop-create-vault.webp`; é uma referência visual existente e não prova o UI de uma versão distribuída. O build só permite nomes de imagem na allowlist do showcase. As capturas do portal em `evidence/screenshots/` mostram a página local e drafts, não o produto instalado nem um lançamento público.
