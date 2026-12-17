// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from 'node:test';
import assert from 'node:assert/strict';
import { createAcademicOnboardingApi, mountAcademicOnboarding } from '../../src/PocketVault.Web/Client/account/academic-onboarding.js';
import { FakeDocument } from './helpers/fake-dom.js';
const tick=()=>new Promise(resolve=>setImmediate(resolve));
const response=(value,status=200)=>({ok:status>=200&&status<300,status,json:async()=>value});

test('a API de conclusão lê o estado com cookie e sem cache e rejeita respostas inválidas',async()=>{
    const calls=[];
    const api=createAcademicOnboardingApi({fetchImpl:async(path,options)=>{calls.push({path,options});return response({required:true,active:false,emailConfirmed:true});}});
    assert.deepEqual(await api.read(),{required:true,active:false,emailConfirmed:true});
    assert.equal(calls[0].path,'/api/account/onboarding');assert.equal(calls[0].options.credentials,'same-origin');assert.equal(calls[0].options.cache,'no-store');
    await assert.rejects(createAcademicOnboardingApi({fetchImpl:async()=>response({required:'sim'})}).read());
    await assert.rejects(createAcademicOnboardingApi({fetchImpl:async()=>response({},401)}).read());
    assert.equal(api.checkout,undefined,'não existe checkout');
});

function setup(state,location={hash:''},account={requestEmailVerification:async()=>{}},history={replaceState(){}}){
    const doc=new FakeDocument(),root=doc.createElement('section');
    for(const [tag,name] of [['p','status'],['button','refresh'],['button','resend'],['button','confirm-email'],['a','continue']]){const n=doc.createElement(tag);n.setAttribute('data-onboarding-'+name,'');root.append(n);}
    mountAcademicOnboarding(root,{api:{read:async()=>state()},account,location,history});return root;
}

test('email por confirmar não anuncia conta ativa nem mostra continuação',async()=>{
    const root=setup(()=>({required:true,active:false,emailConfirmed:false}));await tick();
    assert.equal(root.querySelector('[data-onboarding-continue]').hidden,true);
    assert.equal(root.querySelector('[data-onboarding-resend]').hidden,false);
    assert.match(root.querySelector('[data-onboarding-status]').textContent,/Confirma o endereço/);
});

test('conta ativa mostra a continuação, sem planos nem pagamento',async()=>{
    const root=setup(()=>({required:true,active:true,emailConfirmed:true}));await tick();
    assert.equal(root.querySelector('[data-onboarding-continue]').hidden,false);
    assert.doesNotMatch(root.querySelector('[data-onboarding-status]').textContent,/plano|pagamento|Stripe/i);
});

test('a prova do email sai do endereço e só é usada após confirmação explícita',async()=>{
    const calls=[],history=[];let verified=false;const token='A'.repeat(43);
    const root=setup(()=>({required:true,active:false,emailConfirmed:verified}),{hash:'#verify='+token,pathname:'/account/setup',search:''},{confirmEmail:async(...args)=>{calls.push(args);verified=true;}},{replaceState:(...args)=>history.push(args)});
    await tick();assert.equal(history[0][2],'/account/setup');assert.equal(calls.length,0);
    assert.equal(root.querySelector('[data-onboarding-confirm-email]').hidden,false);
    root.querySelector('[data-onboarding-confirm-email]').dispatch('click');await tick();
    assert.deepEqual(calls,[[token,'verify']]);
});
