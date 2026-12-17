// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from 'node:test';
import assert from 'node:assert/strict';
import { FakeDocument } from './helpers/fake-dom.js';
import { mountCustomers } from '../../src/PocketVault.Web/Client/admin/customers.js';
const tick=()=>new Promise(resolve=>setImmediate(resolve));
const id='00000000-0000-0000-0000-000000000001';
function setup(permissions=8,request=async()=>({accountId:id,email:'<img onerror=1>',emailVerified:true,hasTotp:true,onboardingActivated:false})){
    const root=new FakeDocument().createElement('div'),calls=[];
    mountCustomers(root,{locale:'en',session:{permissions},api:{request:async path=>{calls.push(path);return request(path);}}});return{root,calls};
}
function submit(root,value){root.querySelector('input').value=value;root.querySelector('form').dispatch('submit',{preventDefault(){}});}
test('customer lookup denies missing permission without network',()=>{const {root,calls}=setup(0);assert.equal(root.querySelector('form'),null);assert.equal(calls.length,0);});
test('invalid account identifier never reaches the API',async()=>{const {root,calls}=setup();submit(root,'../private');await tick();assert.equal(calls.length,0);assert.match(root.textContent,/valid account/);});
test('lookup uses administrative endpoint and renders private metadata as text',async()=>{const {root,calls}=setup();submit(root,id);await tick();assert.deepEqual(calls,['/customers/'+id]);assert.match(root.textContent,/<img onerror=1>/);assert.equal(root.querySelector('img'),null);assert.match(root.textContent,/Onboarding completed/);assert.doesNotMatch(root.textContent,/plan|family|rights/i);});
test('detached lookup never paints late account data',async()=>{let resolve;const {root}=setup(8,()=>new Promise(r=>resolve=r));submit(root,id);root.isConnected=false;resolve({accountId:id,email:'synthetic@example.test'});await tick();assert.doesNotMatch(root.textContent,/synthetic@example/);});
