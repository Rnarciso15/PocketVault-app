// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from 'node:test';import assert from 'node:assert/strict';
import {createFolderPicker} from '../../src/PocketVault.Web/Client/ui/folder-picker.js';
function fixture(current=''){
 const doc={createElement:()=>({})};const select=new EventTarget();Object.assign(select,{ownerDocument:doc,value:'',children:[],replaceChildren(...items){this.children=items}});
 const input={value:current,focus(){this.focused=true}},custom={hidden:false};let changes=0;
 const picker=createFolderPicker(select,input,custom,()=>changes++);
 const choose=value=>{select.value=value;select.dispatchEvent(new Event('change'))};
 return {select,input,custom,picker,choose,get changes(){return changes}};
}
test('existing folders are sorted/deduplicated and selection updates the original payload field',()=>{
 const f=fixture();f.picker.refresh(['Trabalho','Casa','trabalho','',null]);
 assert.deepEqual(f.select.children.map(x=>x.textContent),['Sem pasta','Casa','Trabalho','Nova pasta…']);
 f.choose('folder-1');assert.equal(f.input.value,'Trabalho');assert.equal(f.custom.hidden,true);assert.equal(f.changes,1);
 f.choose('');assert.equal(f.input.value,'');
});
test('editing preserves exact existing text and includes a freshly received folder',()=>{
 const f=fixture('trabalho');f.picker.refresh(['Trabalho']);assert.equal(f.select.value,'folder-0');assert.equal(f.input.value,'trabalho');assert.equal(f.changes,0);
 f.input.value='Pasta do servidor';f.picker.refresh([]);assert.equal(f.select.children[1].textContent,'Pasta do servidor');assert.equal(f.input.value,'Pasta do servidor');
});
test('new folder reveals a labelled text field; clearing drops decrypted options and names',()=>{
 const f=fixture('Casa');f.picker.refresh(['Casa']);f.choose('new');assert.equal(f.custom.hidden,false);assert.equal(f.input.focused,true);assert.equal(f.input.value,'');
 f.input.value='Nova pasta sintética';f.picker.clear();assert.equal(f.custom.hidden,true);assert.equal(f.input.value,'');assert.deepEqual(f.select.children,[]);
 f.choose('folder-0');assert.equal(f.input.value,'','cleared internal choices cannot restore the previous name');
});
test('folder names remain inert text and cannot collide with control values',()=>{
 const f=fixture();f.picker.refresh(['new','folder-0','<img src=x onerror=alert(1)>']);
 assert.ok(f.select.children.some(x=>x.textContent==='<img src=x onerror=alert(1)>'));
 const i=f.select.children.find(x=>x.textContent==='new');f.choose(i.value);assert.equal(f.input.value,'new');assert.equal(f.custom.hidden,true);
 f.choose('unknown');assert.equal(f.input.value,'');
});
