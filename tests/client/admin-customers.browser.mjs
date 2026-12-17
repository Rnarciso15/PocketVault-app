// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import puppeteer from '../../docs/help-portal/site/node_modules/puppeteer/lib/puppeteer/puppeteer.js';

const sources = new URL('../../src/PocketVault.Web/Client/admin/', import.meta.url);
const accountId = '00000000-0000-0000-0000-000000000001';
const server = createServer(async (request, response) => {
    response.setHeader('Content-Security-Policy', "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'");
    try {
        if (request.url === '/') {
            response.setHeader('Content-Type', 'text/html');
            response.end('<!doctype html><html lang="en"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Synthetic customer lookup</title><main id="root"></main><script type="module" src="/entry.js"></script>');
        } else if (request.url === '/entry.js') {
            response.setHeader('Content-Type', 'text/javascript');
            response.end(`import { mountCustomers } from '/customers.js';window.violations=[];window.calls=[];document.addEventListener('securitypolicyviolation', e => violations.push(e.violatedDirective));mountCustomers(document.getElementById('root'),{locale:'en',session:{permissions:8},api:{request:async path=>{calls.push(path);return {accountId:'${accountId}',email:'<img src=x onerror=alert(1)>',emailVerified:true,hasTotp:true,onboardingActivated:false};}}});`);
        } else if (['/customers.js', '/api.js'].includes(request.url)) {
            response.setHeader('Content-Type', 'text/javascript');
            response.end(await readFile(new URL(request.url.slice(1), sources)));
        } else { response.writeHead(404); response.end(); }
    } catch { response.writeHead(500); response.end(); }
});
await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
let browser;
try {
    browser = await puppeteer.launch({headless:true, executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe'});
    const page = await browser.newPage(), errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.setViewport({width:390, height:844});
    await page.goto(`http://127.0.0.1:${server.address().port}/`, {waitUntil:'networkidle0'});
    await page.type('input', accountId);
    await page.click('button');
    await page.waitForSelector('dl');
    assert.equal(await page.$eval('dd:nth-of-type(2)', node=>node.textContent), '<img src=x onerror=alert(1)>');
    assert.equal(await page.$('img'), null);
    assert.deepEqual(await page.evaluate(()=>window.calls), ['/customers/'+accountId]);
    assert.deepEqual(await page.evaluate(()=>window.violations), []);
    assert.deepEqual(errors, []);
    console.log('Customer lookup Chrome/CSP synthetic: PASS');
} finally {
    await browser?.close();
    await new Promise(resolve=>server.close(resolve));
}
