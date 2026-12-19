// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// SEO técnico do site público: o que o Google Search Console confere. Não garante posições nos resultados; garante que o
// site não se contradiz (canónico, hreflang, sitemap, noindex) e que os dados estruturados são válidos.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const root = path.join(__dirname, '..');
const origin = 'https://pocketvault.pt';
const read = file => fs.readFileSync(path.join(root, file), 'utf8');
const pages = [];
(function walk(dir) {
  for (const entry of fs.readdirSync(path.join(root, dir), { withFileTypes: true })) {
    if (['node_modules', 'dist', 'build', 'tests', 'downloads', 'assets'].includes(entry.name)) continue;
    const rel = path.posix.join(dir, entry.name);
    if (entry.isDirectory()) walk(rel);
    else if (entry.name === 'index.html') pages.push(rel);
  }
})('.');
const info = file => {
  const html = read(file);
  return {
    file, html,
    noindex: /<meta name="robots" content="[^"]*noindex/.test(html),
    canonical: (html.match(/<link rel="canonical" href="([^"]+)"/) || [])[1],
    description: (html.match(/<meta name="description" content="([^"]*)"/) || [])[1],
    title: (html.match(/<title>([^<]*)<\/title>/) || [])[1],
    alternates: [...html.matchAll(/<link rel="alternate" hreflang="([^"]+)" href="([^"]+)"/g)].map(m => [m[1], m[2]])
  };
};
const all = pages.map(info);
const indexable = all.filter(page => !page.noindex);
const sitemap = read('sitemap.xml');
const sitemapUrls = [...sitemap.matchAll(/<loc>([^<]+)<\/loc>/g)].map(m => m[1]);
const urlOf = file => file === 'index.html' ? `${origin}/` : `${origin}/${file.replace(/index\.html$/, '')}`;

test('cada página indexável tem título, descrição de tamanho útil e canónico para si própria', () => {
  assert.ok(indexable.length >= 10);
  for (const page of indexable) {
    assert.ok(page.title && page.title.length <= 70, `${page.file}: título em falta ou longo demais`);
    assert.ok(page.description && page.description.length >= 50 && page.description.length <= 170, `${page.file}: descrição em falta ou fora de 50–170 caracteres`);
    assert.equal(page.canonical, urlOf(page.file), `${page.file}: o canónico tem de ser o próprio endereço`);
  }
  const titles = indexable.map(page => page.title);
  assert.equal(new Set(titles).size, titles.length, 'títulos repetidos entre páginas indexáveis');
});

test('o sitemap lista exatamente as páginas indexáveis, sem duplicados nem páginas noindex', () => {
  assert.deepEqual([...sitemapUrls].sort(), indexable.map(page => page.canonical).sort());
  assert.equal(new Set(sitemapUrls).size, sitemapUrls.length);
  for (const page of all.filter(page => page.noindex)) assert.ok(!sitemapUrls.includes(urlOf(page.file)), `${page.file} é noindex e está no sitemap`);
});

test('o hreflang é recíproco, aponta para páginas indexáveis e inclui a própria página', () => {
  const byUrl = new Map(indexable.map(page => [page.canonical, page]));
  for (const page of indexable.filter(item => item.alternates.length)) {
    assert.ok(page.alternates.some(([, href]) => href === page.canonical), `${page.file}: o hreflang não inclui a própria página`);
    for (const [, href] of page.alternates) {
      const other = byUrl.get(href);
      assert.ok(other, `${page.file}: hreflang para uma página que não está indexável (${href})`);
      assert.ok(other.alternates.some(([, back]) => back === page.canonical), `${page.file} <-> ${href}: hreflang não recíproco`);
    }
  }
});

test('robots.txt permite o site e aponta para o sitemap', () => {
  const robots = read('robots.txt');
  assert.match(robots, /^User-agent: \*$/m);
  assert.doesNotMatch(robots.split(/^User-agent: /m).find(group => group.startsWith('*')), /^Disallow:\s*\/\s*$/m);
  assert.match(robots, new RegExp(`^Sitemap: ${origin}/sitemap\.xml$`, 'm'));
});

test('as páginas iniciais têm Open Graph/Twitter completos e dados estruturados válidos sem alegações a mais', () => {
  for (const file of ['index.html', 'en/index.html']) {
    const { html, canonical, description } = info(file);
    for (const property of ['og:type', 'og:title', 'og:description', 'og:url', 'og:image', 'og:image:alt', 'og:site_name'])
      assert.match(html, new RegExp(`<meta property="${property}" content="[^"]+"`), `${file}: falta ${property}`);
    assert.match(html, /<meta name="twitter:card" content="summary">/);
    const blocks = [...html.matchAll(/<script type="application\/ld\+json">([\s\S]*?)<\/script>/g)].map(m => JSON.parse(m[1]));
    assert.equal(blocks.length, 1, `${file}: um bloco JSON-LD`);
    const graph = blocks[0]['@graph'];
    const site = graph.find(node => node['@type'] === 'WebSite');
    const app = graph.find(node => node['@type'] === 'SoftwareApplication');
    assert.equal(blocks[0]['@context'], 'https://schema.org');
    assert.equal(site.url, origin + '/');
    assert.equal(app.name, 'PocketVault');
    assert.equal(app.description, description);
    assert.equal(app.isAccessibleForFree, true);
    assert.equal(app.offers.price, '0');
    // Sem alegações que o produto ainda não prova: nada de avaliações, classificações, downloads nem licença em avaliação.
    for (const forbidden of ['aggregateRating', 'review', 'ratingValue', 'downloadUrl', 'installUrl'])
      assert.ok(!(forbidden in app), `${file}: o JSON-LD não pode declarar ${forbidden}`);
  }
});

test('páginas de ajuda movidas e a instalação da extensão não entram nos resultados de pesquisa', () => {
  for (const file of ['guide/index.html', 'en/guide/index.html', 'trust/index.html', 'en/trust/index.html', 'extension/index.html', 'en/extension/index.html'])
    assert.ok(all.find(page => page.file === file).noindex, `${file} devia ser noindex`);
});

test('security.txt (RFC 9116) tem Contact, Expires futuro dentro de um ano e Canonical, e é publicado pela build', () => {
  const text = read('.well-known/security.txt');
  assert.match(text, /^Contact: mailto:[^\s@]+@pocketvault\.pt$/m);
  const expires = new Date((text.match(/^Expires: (.+)$/m) || [])[1]);
  assert.ok(expires > new Date(), 'Expires já passou: renovar o ficheiro');
  assert.ok(expires < new Date(Date.now() + 366 * 24 * 3600 * 1000), 'Expires a mais de um ano (RFC 9116 recomenda menos de um ano)');
  assert.match(text, /^Canonical: https:\/\/pocketvault\.pt\/\.well-known\/security\.txt$/m);
  assert.match(read('vite.config.mjs'), /'\.well-known\/security\.txt'/);
});

test('entidade da marca partilha identificadores entre os idiomas, sem falsas avaliações', () => {
  const graphs = ['index.html', 'en/index.html'].map(file => {
    const html = read(file);
    const json = html.match(/<script type="application\/ld\+json">([\s\S]*?)<\/script>/);
    assert.ok(json, file);
    const graph = JSON.parse(json[1])['@graph'];
    assert.equal(graph.filter(node => node['@type'] === 'SoftwareApplication').length, 1);
    assert.equal(graph.filter(node => node['@type'] === 'WebSite').length, 1);
    assert.equal(graph.filter(node => node['@type'] === 'WebPage').length, 2);
    return graph;
  });
  const entity = graph => graph.find(node => node['@type'] === 'SoftwareApplication');
  assert.equal(entity(graphs[0])['@id'], entity(graphs[1])['@id']);
  assert.equal(entity(graphs[0]).codeRepository, 'https://github.com/Rnarciso15/PocketVault-app');
  assert.equal(entity(graphs[0]).license, 'https://github.com/Rnarciso15/PocketVault-app/blob/main/LICENSE');
  assert.deepEqual(entity(graphs[0]).alternateName, ['Pocket Vault', 'PocketVault Password Manager']);
  for (const graph of graphs) {
    const publisher = graph.find(node => node['@type'] === 'Person');
    assert.equal(publisher.name, 'Rodrigo Narciso');
    assert.equal(entity(graph).creator['@id'], publisher['@id']);
    assert.ok(publisher.sameAs.includes('https://github.com/Rnarciso15'));
    assert.equal(Object.hasOwn(entity(graph), 'aggregateRating'), false);
  }
});

test('landing pages provide distinct official answers without duplicate FAQ schema', () => {
  for (const file of ['index.html', 'en/index.html']) {
    const html = read(file);
    assert.equal((html.match(/data-faq="identity-/g) || []).length, 5);
    assert.match(html, /https:\/\/github\.com\/Rnarciso15\/PocketVault-app/);
    assert.match(html, /Rodrigo Narciso/);
    assert.doesNotMatch(html, /"@type":"FAQPage"/);
  }
});

test('robots.txt separates search access from training and protects private routes', () => {
  const robots = read('robots.txt');
  const groups = [...robots.split(/(?=^User-agent: )/m)].filter(group => group.startsWith('User-agent: '));
  const get = name => groups.find(group => group.startsWith('User-agent: ' + name + '\n'));
  for (const agent of ['OAI-SearchBot', 'Claude-SearchBot', 'Claude-User', 'PerplexityBot'])
    assert.match(get(agent), /^Allow: \/$/m, agent);
  for (const agent of ['GPTBot', 'ClaudeBot', 'Google-Extended'])
    assert.match(get(agent), /^Disallow: \/$/m, agent);
  for (const group of groups.filter(group => !/^(?:User-agent: GPTBot|User-agent: ClaudeBot|User-agent: Google-Extended)/.test(group)))
    for (const route of ['/api/', '/entrar', '/admin/', '/vault/', '/recovery'])
      assert.ok(group.includes('Disallow: ' + route), route);
  assert.match(read('vite.config.mjs'), /'llms\.txt'/);
  assert.match(read('llms.txt'), /https:\/\/github\.com\/Rnarciso15\/PocketVault-app/);
});

test('sitemap supplies reciprocal language alternatives and default locale', () => {
  for (const match of sitemap.matchAll(/<url>([\s\S]*?)<\/url>/g)) {
    const entry = match[1];
    const loc = entry.match(/<loc>([^<]+)<\/loc>/)[1];
    const page = indexable.find(item => item.canonical === loc);
    assert.ok(page, loc);
    for (const [locale, href] of page.alternates)
      assert.ok(entry.includes(`hreflang="${locale}" href="${href}"`), `${loc}: ${locale} differs from HTML`);
    for (const locale of ['pt-PT','en','x-default'])
      assert.match(entry, new RegExp('hreflang="' + locale + '"'), locale);
  }
});

test('o footer FAQ liga às fontes oficiais e ao Help Centre nos dois idiomas', () => {
  for (const [file, language] of [['index.html','pt-PT'], ['en/index.html','en']]) {
    const html = read(file);
    const faq = html.slice(html.indexOf('faq-section'), html.indexOf('<section class="launch"'));
    assert.match(faq, /href="https:\/\/github\.com\/Rnarciso15\/PocketVault-app"/);
    assert.ok(faq.includes('https://help.pocketvault.pt/' + language + '/'));
  }
});
