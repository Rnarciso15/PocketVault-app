// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const root = path.resolve(__dirname, '..');

test('both languages load one module and expose the LCP image without motion gating', () => {
  for (const file of ['index.html', 'en/index.html']) {
    const html = fs.readFileSync(path.join(root, file), 'utf8');
    // O JSON-LD (SEO) é dados, não código: só conta o script executável.
    assert.equal((html.match(/<script (?![^>]*type="application\/ld\+json")/g) || []).length, 1);
    assert.match(html, /<script type="module" src="(?:\.\.\/)?main\.js"><\/script>/);
    assert.match(html, /assets\/showcase\/desktop-entries-1440\.webp/);
    assert.match(html, /fetchpriority="high"/);
    assert.doesNotMatch(html, /class="hero-(?:copy|visual)" data-reveal/);
    assert.match(html, /connect-src 'none'/);
  }
});

test('content is not gated by scroll reveals and reduced motion is preserved', () => {
  const js = fs.readFileSync(path.join(root, 'main.js'), 'utf8');
  const css = fs.readFileSync(path.join(root, 'styles.css'), 'utf8');
  assert.doesNotMatch(js, /motion\.js|IntersectionObserver/);
  assert.doesNotMatch(css, /motion-ready|\[data-reveal\]/);
  assert.doesNotMatch(js, /getBoundingClientRect|offsetHeight|offsetWidth|scrollHeight/);
  assert.doesNotMatch(css, /transition:\s*(?:all|width|height)/);
  assert.match(css, /prefers-reduced-motion: reduce/);
});

test('production build has both routes, hashed local resources and crawler files', { skip: !process.env.MARKETING_BUILD_TEST }, () => {
  const dist = path.join(root, 'dist');
  for (const file of ['index.html', 'en/index.html']) {
    const html = fs.readFileSync(path.join(dist, file), 'utf8');
    assert.match(html, /src="\/assets\/[^" ]+-[\w-]+\.js"/);
    assert.match(html, /href="\/assets\/[^" ]+-[\w-]+\.css"/);
    assert.doesNotMatch(html, /<script(?![^>]*src=)[^>]*>[^<]+|data:image|@vite\/client/);
    for (const match of html.matchAll(/(?:src|href)="(\/assets\/[^"?#]+)"/g)) {
      assert.ok(fs.existsSync(path.join(dist, match[1])), match[1]);
    }
  }
  assert.match(fs.readFileSync(path.join(dist, 'robots.txt'), 'utf8'), /User-agent: \*/);
  assert.ok(fs.existsSync(path.join(dist, 'sitemap.xml')));
  assert.ok(fs.existsSync(path.join(dist, 'assets/showcase/desktop-entries.png')));
  assert.match(fs.readFileSync(path.join(dist, 'web.config'), 'utf8'), /immutable/);
  assert.equal(fs.existsSync(path.join(dist, 'package.json')), false);
  assert.equal(fs.existsSync(path.join(dist, 'tests')), false);
});
