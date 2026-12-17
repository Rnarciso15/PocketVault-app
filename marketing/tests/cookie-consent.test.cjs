// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const root = path.join(__dirname, '..');
const read = file => fs.readFileSync(path.join(root, file), 'utf8').replace(/\r\n/g, '\n');
const pages = [
  ['index.html', 'Preferências de cookies'], ['support/index.html', 'Preferências de cookies'],
  ['feedback/index.html', 'Preferências de cookies'],
  ['en/index.html', 'Cookie preferences'], ['en/support/index.html', 'Cookie preferences'],
  ['en/feedback/index.html', 'Cookie preferences']
];

for (const [file, label] of pages) {
  test(`${file} tem a ligação persistente «${label}» no rodapé`, () => {
    const html = read(file);
    const footer = /<footer[\s\S]*?<\/footer>/.exec(html)[0];
    const buttons = footer.match(/<button[^>]*data-consent-open[^>]*>[^<]*<\/button>/g) ?? [];
    assert.equal(buttons.length, 1);
    assert.match(buttons[0], /type="button"/);
    assert.ok(buttons[0].includes(`>${label}</button>`) || buttons[0].includes(`>${label} </button>`), buttons[0]);
    assert.doesNotMatch(footer, /\sstyle\s*=|\sonclick\s*=/i);
  });
}

test('os dois pontos de entrada carregam o módulo do banner', () => {
  assert.match(read('main.js'), /import '\.\/cookie-consent\.js';/);
  assert.match(read('public-pages.js'), /import '\.\/cookie-consent\.js';/);
});

test('o módulo da superfície usa a base partilhada, o seu CSS e declara o inventário, sem origens nem rede', () => {
  const js = read('cookie-consent.js');
  assert.match(js, /design-system\/components\/consent\/consent-banner\.js/);
  assert.match(js, /design-system\/components\/consent\/consent\.css/);
  assert.match(js, /mountConsent\(/);
  assert.ok(js.includes("'/cookies/'"));
  assert.ok(js.includes("'/en/cookies/'"));
  assert.doesNotMatch(js, /https?:\/\/|fetch\(|XMLHttpRequest|sendBeacon|innerHTML|document\.cookie/);
});

test('a política de segurança do site não foi alterada pelo banner', () => {
  const config = read('web.config');
  const policy = /name="Content-Security-Policy" value="([^"]+)"/.exec(config)[1];
  // 2026-11-18: media-src 'self' é o único alargamento (vídeos do Guia, só do próprio site); o banner não mexe na política.
  assert.equal(policy, "default-src 'none'; style-src 'self'; img-src 'self'; media-src 'self'; script-src 'self'; connect-src 'none'; font-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'");
});
