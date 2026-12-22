// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from 'node:test';
import assert from 'node:assert/strict';
import { createProfileNameApi, mountProfileName, splitDisplayName } from '../../src/PocketVault.Web/Client/account/profile-name.js';
import { FakeDocument } from './helpers/fake-dom.js';

const response=(value,status=200)=>({ok:status>=200&&status<300,status,json:async()=>value});
const tick=async()=>{for(let i=0;i<8;i++)await new Promise(resolve=>setTimeout(resolve,0));};

test('the profile name read is a same-origin no-store GET and the write goes through CSRF with trimmed parts',async()=>{
    const calls=[];const api=createProfileNameApi({fetchImpl:async(path,options)=>{calls.push({path,options});return path.endsWith('antiforgery')?response({requestToken:'synthetic'}):path==='/api/account/profile'&&options.method==='PUT'?response(null,204):response({displayName:null,nameRequired:true});}});
    assert.deepEqual(await api.read(),{displayName:null,nameRequired:true});
    assert.equal(calls[0].path,'/api/account/profile');assert.equal(calls[0].options.credentials,'same-origin');assert.equal(calls[0].options.cache,'no-store');
    await api.save('  Rita ',' Sintética ');
    assert.equal(calls[2].options.method,'PUT');assert.equal(calls[2].options.headers.RequestVerificationToken,'synthetic');
    assert.deepEqual(JSON.parse(calls[2].options.body),{firstName:'Rita',lastName:'Sintética'});
});

test('invalid names never leave the browser',async()=>{
    let calls=0;const api=createProfileNameApi({fetchImpl:async()=>{calls++;return response(null,204);}});
    for(const [first,last] of [['',''],['Rita',''],['','Sintética'],['R'.repeat(65),'S'],['Rita','a@b.pt'],['Ri\u0000ta','S'],[null,'S']])
        await assert.rejects(api.save(first,last),/invalid-name/);
    assert.equal(calls,0);
});

test('an account without a name asks for it with empty fields; saving refills them from the server (no repeated text above)',async()=>{
    const doc=new FakeDocument();const root=doc.createElement('div');const saved=[];let state={displayName:null,nameRequired:true};
    mountProfileName(root,{api:{read:async()=>state,save:async(first,last)=>{saved.push([first,last]);state={displayName:`${first} ${last}`,nameRequired:false};}}});
    await tick();
    assert.match(root.textContent,/Completa o nome e o apelido/);
    assert.doesNotMatch(root.textContent,/Sem nome/);
    const inputs=root.querySelectorAll('input');
    assert.deepEqual(inputs.map(i=>[i.autocomplete,i.maxLength,i.required]),[['given-name',64,true],['family-name',64,true]]);
    assert.deepEqual(inputs.map(i=>i.value),['','']);
    inputs[0].value='Rita';inputs[1].value='Sintética';
    root.querySelector('form').dispatch('submit');await tick();
    assert.deepEqual(saved,[['Rita','Sintética']]);
    assert.deepEqual(inputs.map(i=>i.value),['Rita','Sintética']);
    assert.doesNotMatch(root.textContent,/Completa o nome/);
    assert.match(root.textContent,/Nome guardado/);
    assert.equal(root.querySelector('button').disabled,false);
    assert.equal(root.querySelector('button').dataset.busy,undefined);
});

test('a named account opens with the saved name already in the two inputs',async()=>{
    const doc=new FakeDocument();const root=doc.createElement('div');
    mountProfileName(root,{api:{read:async()=>({displayName:'Rita Maria Sintética',nameRequired:false}),save:async()=>{}}});
    await tick();
    assert.deepEqual(root.querySelectorAll('input').map(i=>i.value),['Rita','Maria Sintética']);
    assert.deepEqual([splitDisplayName(null),splitDisplayName('  Rita  '),splitDisplayName('A B')],[{firstName:'',lastName:''},{firstName:'Rita',lastName:''},{firstName:'A',lastName:'B'}]);
});

test('the save button shows a spinner and a progress phrase while the request runs, then returns to normal',async()=>{
    const doc=new FakeDocument();const root=doc.createElement('div');let release;
    mountProfileName(root,{api:{read:async()=>({displayName:'Rita Sintética',nameRequired:false}),save:()=>new Promise(resolve=>{release=resolve;})}});
    await tick();
    const button=root.querySelector('button');
    root.querySelector('form').dispatch('submit');await tick();
    assert.equal(button.disabled,true);assert.equal(button.dataset.busy,'');
    assert.match(button.textContent,/A guardar…/);
    assert.equal(button.childNodes[0].className,'pv-spinner pv-spinner--inline');
    release();await tick();
    assert.equal(button.disabled,false);assert.equal(button.textContent,'Guardar nome');
});

test('a refused name keeps the form and says what to fix in plain pt-PT without exposing server detail',async()=>{
    const doc=new FakeDocument();const root=doc.createElement('div');
    mountProfileName(root,{api:{read:async()=>({displayName:null,nameRequired:true}),save:async()=>{throw Object.assign(new Error('x'),{status:400,code:'invalid-name'});}}});
    await tick();
    const inputs=root.querySelectorAll('input');inputs[0].value='Rita';inputs[1].value='Sintética';
    root.querySelector('form').dispatch('submit');await tick();
    assert.match(root.textContent,/Escreve o nome e o apelido/);
    assert.doesNotMatch(root.textContent,/invalid-name|400/);
    assert.equal(root.querySelectorAll('input').length,2);
});

test('opened from the email link: the name refused before the confirmation loads with reload() and the error goes away',async()=>{
    const doc=new FakeDocument();const root=doc.createElement('div');let confirmed=false;
    const name=mountProfileName(root,{api:{read:async()=>{if(!confirmed)throw Object.assign(new Error('refused'),{status:403});return {displayName:'Rita Sintética',nameRequired:false};},save:async()=>{}}});
    await tick();
    assert.match(root.textContent,/Não foi possível carregar/);
    confirmed=true;await name.reload();
    assert.doesNotMatch(root.textContent,/Não foi possível carregar/);
    assert.deepEqual(root.querySelectorAll('input').map(i=>i.value),['Rita','Sintética']);
});
