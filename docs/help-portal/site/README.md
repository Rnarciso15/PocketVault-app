# Build local do Help Center

Requer Node `>=22.13` e Chrome/Chromium local para gerar Mermaid. O site publicado é estático; não inclui Node, Chrome ou `node_modules`.

```powershell
npm ci --ignore-scripts
npm test
npm run validate:releases
npm run build
npm run build:preview
npm run preview
```

`build` cria `.generated-production/` para PT-PT/EN e verifica a release atual contra a API oficial do GitHub; requer rede. `build:preview` cria `.generated-preview/`, inclui drafts/review, marca todas as páginas `noindex` e não valida a API. `npm run preview` serve apenas em `127.0.0.1:4174`. Configure `PUPPETEER_EXECUTABLE_PATH` se o executável Chrome não for descoberto automaticamente.

O artefacto de produção preserva aliases PT sem prefixo, canonicaliza-os para `/pt-PT/` e publica rascunhos apenas se `status: published`. Nunca apontar um comando de publicação para o preview. DNS, MonsterASP e publicação não são controlados pelos scripts. Ver o [processo e rollback](../../releases/process.md).

## Imagens, vídeos e traduções (2026-11-24)

Os media vivem em `../media/` (lista autorizada: `manifest.json`). Um artigo mostra um vídeo com um bloco `video` seguido do id do manifesto, e uma imagem com `![alt](/media/ficheiro.webp "legenda")`. Os scripts que os geram (FFmpeg e Chrome locais, sem dependências novas) estão descritos em [media-guidelines.md](../media-guidelines.md): `capture-web-media.mjs`, `prepare-desktop-media.mjs`, `build-media-manifest.mjs`. Depois de rever o texto PT, `node scripts/update-translation-digests.mjs` atualiza os digests das traduções EN (`--check` só verifica). Nota: o `build` de produção verifica a release remota; sem rede, usa `node scripts/build-site.mjs --skip-release-check`.
