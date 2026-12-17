// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test=require('node:test');const assert=require('node:assert/strict');const fs=require('node:fs');const path=require('node:path');const root=path.resolve(__dirname,'..');
for(const lang of ['', 'en/'])for(const route of ['feedback','support'])test(`${lang}${route} has accessible local page`,()=>{const h=fs.readFileSync(path.join(root,lang,route,'index.html'),'utf8');assert.match(h,/<main id="conteudo"/);assert.match(h,/type="module"/);assert.doesNotMatch(h,/\son\w+=|<script(?![^>]*src=)|style="/);assert.match(h,/name="description"/);if(['feedback','support'].includes(route)){assert.match(h,/connect-src 'self'/);assert.match(h,/<form/);assert.match(h,/aria-live="polite"/);assert.match(h,/name="website"/);}});
test('forms never persist content or interpret it as HTML',()=>{const j=fs.readFileSync(path.join(root,'public-forms.js'),'utf8');assert.doesNotMatch(j,/innerHTML|localStorage|sessionStorage|console\./);assert.match(j,/RequestVerificationToken/);assert.doesNotMatch(j,/withdraw-consent/);assert.match(j,/requestToken/);assert.match(j,/textContent/);});

test('new browser files preserve UTF-8 and never expose script-enabling CSP relaxations',()=>{
  for(const file of ['public-forms.js','public-pages.css','vite.config.mjs']){
    const value=fs.readFileSync(path.join(root,file),'utf8');
    assert.doesNotMatch(value,/\uFFFD|Ã[\u0080-\u00BF]|unsafe-inline|unsafe-eval|eval\(/);
  }
});

test('o formulário liga à privacidade antes do envio', () => {
  for (const file of ['feedback/index.html', 'en/feedback/index.html']) {
    const html = fs.readFileSync(path.join(root, file), 'utf8');
    assert.match(html, /id="feedback-notice"[^>]*>[\s\S]*?data-legal-document="privacy"/);
    assert.ok(html.indexOf('id="feedback-notice"') < html.indexOf('type="submit"'));
  }
});

test('a política de privacidade descreve a retenção do feedback com o mesmo prazo do formulário',()=>{
  for(const p of ['../design-system/components/legal/legal-content.js']){const html=fs.readFileSync(path.join(root,p),'utf8');assert.match(html,/365/);assert.doesNotMatch(html,/must be completed before public availability|devem ser completados antes de disponibilização pública/);}
});
