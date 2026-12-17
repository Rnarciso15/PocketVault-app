// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Aplica o rodapé oficial (design-system/components/footer) a todas as páginas HTML do site. Idempotente:
//   node build/apply-footer.mjs          reescreve os ficheiros
//   node build/apply-footer.mjs --check  falha (exit 1) se alguma página estiver desatualizada (usado pelo teste)
// As duas landings usam o contexto "landing"; as restantes páginas públicas usam "site".
import { readFileSync, writeFileSync, readdirSync, statSync } from 'node:fs';
import { join, relative, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { renderFooter } from '../../design-system/components/footer/render-footer.mjs';

const root = join(fileURLToPath(new URL('.', import.meta.url)), '..');
const skip = new Set(['node_modules', 'dist', 'build', 'tests', 'downloads', 'assets']);
const FOOTER = /<footer\b[\s\S]*?<\/footer>/;
const LEGAL_DIALOG = /\s*<dialog class="legal-dialog"[\s\S]*?<\/dialog>/;

export function pages(dir = root) {
  return readdirSync(dir).flatMap(name => {
    const path = join(dir, name);
    if (statSync(path).isDirectory()) return skip.has(name) ? [] : pages(path);
    return name === 'index.html' && !/http-equiv="refresh"/i.test(readFileSync(path, 'utf8')) ? [path] : [];
  });
}

export function expected(path, html) {
  const rel = relative(root, path).split(sep).join('/');
  const lang = /<html lang="en/.test(html) ? 'en' : 'pt-PT';
  const landing = rel === 'index.html' || rel === 'en/index.html';
  return renderFooter({ lang, context: landing ? 'landing' : 'site' });
}

export function apply(html, path) {
  const footer = expected(path, html);
  let out = html.replace(LEGAL_DIALOG, '');
  // Páginas sem rodapé (guia, confiança, extensão) recebem o oficial a seguir ao <main>.
  out = FOOTER.test(out) ? out.replace(FOOTER, () => footer) : out.replace('</main>', () => '</main>\n' + footer);
  // Todas as páginas carregam o mesmo módulo (consentimento, diálogo legal, formulários).
  const landing = /^(?:en\/)?index\.html$/.test(relative(root, path).split(sep).join('/'));
  if (!landing && !/src="\/public-pages\.js"/.test(out)) out = out.replace('</head>', '<script type="module" src="/public-pages.js"></script></head>');
  return out;
}

if (import.meta.url === `file://${process.argv[1].replace(/\\/g, '/')}` || process.argv[1]?.endsWith('apply-footer.mjs')) {
  const check = process.argv.includes('--check');
  const stale = [];
  for (const path of pages()) {
    const original = readFileSync(path, 'utf8');
    const eol = original.includes('\r\n') ? '\r\n' : '\n';
    const updated = apply(original.replace(/\r\n/g, '\n'), path).replace(/\n/g, eol);
    if (updated !== original) { stale.push(relative(root, path)); if (!check) writeFileSync(path, updated); }
  }
  console.log(check ? (stale.length ? `desatualizadas: ${stale.join(', ')}` : 'rodapés em dia') : `atualizadas: ${stale.length}`);
  process.exit(check && stale.length ? 1 : 0);
}
