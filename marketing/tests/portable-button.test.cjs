// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const root = path.resolve(__dirname, '..');

test('a landing oferece «Instalar numa pen» ao lado da Microsoft Store, sem hash nem texto de beta', () => {
  const pages = [
    ['index.html', 'Instalar numa pen', 'https://help.pocketvault.pt/pt-PT/desktop/instalar-numa-pen/'],
    ['en/index.html', 'Install on a USB stick', 'https://help.pocketvault.pt/en/desktop/install-on-a-usb-stick/']
  ];
  for (const [page, label, href] of pages) {
    const html = fs.readFileSync(path.join(root, page), 'utf8');
    const launch = html.slice(html.indexOf('class="launch-panel"'));
    assert.ok(launch.includes(`<a class="button button-secondary portable-button" id="portable" href="${href}">${label}</a>`), page);
    assert.ok(launch.indexOf('apps.microsoft.com') < launch.indexOf('portable-button'), 'a Store continua primeiro');
  }
});

test('o botão Portable não introduz JavaScript nem estilos inline', () => {
  for (const page of ['index.html', 'en/index.html']) {
    const html = fs.readFileSync(path.join(root, page), 'utf8');
    const anchor = html.match(/<a class="button button-secondary portable-button"[^>]*>/)[0];
    assert.doesNotMatch(anchor, /\sstyle=|\sonclick=|javascript:/i);
  }
});
