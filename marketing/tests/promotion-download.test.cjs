// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

for (const page of ['index.html', 'en/index.html']) {
  test(`${page}: the download card shows Windows requirements and the official Store badge`, () => {
    const html = fs.readFileSync(path.resolve(__dirname, '..', page), 'utf8');
    const start = html.indexOf('<section class="launch"');
    assert.notEqual(start, -1);
    const launch = html.slice(start, html.indexOf('</section>', start));
    assert.match(launch, /Windows 10 \(19041 (?:ou superior|or later)\) (?:ou|or) Windows 11 · x64/);
    assert.match(launch, /<a class="store-badge download-button"[^>]*><img [^>]*microsoft-store-[^"]+\.svg"[^>]+alt="[^"]+"/);
    assert.doesNotMatch(launch, /launch-steps|launch-followup|<form|<input|<iframe/);
  });
}
