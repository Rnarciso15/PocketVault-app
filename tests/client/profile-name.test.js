// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from 'node:test';
import assert from 'node:assert/strict';
import { createProfileNameApi, mountProfileName } from '../../src/PocketVault.Web/Client/account/profile-name.js';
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

test('an account without a name shows "Sem nome", asks for it and saves it; a named account shows the name',async()=>{
    const doc=new FakeDocument();const root=doc.createElement('div');const saved=[];let state={displayName:null,nameRequired:true};
    mountProfileName(root,{api:{read:async()=>state,save:async(first,last)=>{saved.push([first,last]);state={displayName:`${first} ${last}`,nameRequired:false};}}});
    await tick();
    assert.match(root.textContent,/Sem nome/);
    assert.match(root.textContent,/Completa o nome e o apelido/);
    const inputs=root.querySelectorAll('input');
    assert.deepEqual(inputs.map(i=>[i.autocomplete,i.maxLength,i.required]),[['given-name',64,true],['family-name',64,true]]);
    inputs[0].value='Rita';inputs[1].value='Sintética';
    root.querySelector('form').dispatch('submit');await tick();
    assert.deepEqual(saved,[['Rita','Sintética']]);
    assert.match(root.textContent,/Rita Sintética/);
    assert.doesNotMatch(root.textContent,/Sem nome/);
    assert.match(root.textContent,/Nome guardado/);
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
