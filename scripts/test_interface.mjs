import assert from 'node:assert/strict';
import {filterProducts,fold} from '../src/Orders.Service/wwwroot/interface.mjs';
const items=[
 {sku:'A-10',name:'Đèn bàn',stock:12,isActive:true,priceVnd:20},
 {sku:'A-2',name:'Đế sạc',stock:0,isActive:false,priceVnd:24},
 {sku:'A-5',name:'Quạt',stock:2,isActive:true,priceVnd:12},
 {sku:'A-4',name:'Loa',stock:0,isActive:true,priceVnd:12},
 {sku:'A-3',name:'Chuột',stock:1,isActive:true,priceVnd:15},
];
const get=options=>filterProducts(items,{query:'',low:2,high:12,category:p=>p.sku==='A-4'?'Âm thanh':'',...options}).map(p=>p.sku);
assert.equal(fold(' ĐÈN BÀN '),'den ban');
assert.deepEqual(get({query:'DEN bAn'}),['A-10']);
assert.deepEqual(get({query:'am thanh'}),['A-4']);
assert.deepEqual(get({level:'out'}),['A-4']);
assert.deepEqual(get({level:'off'}),['A-2']);
assert.deepEqual(get({level:'high'}),['A-10']);
assert.deepEqual(get({level:'low',sort:'stock-down'}),['A-5','A-3']);
assert.deepEqual(get({level:'ok',high:13}),['A-10']);
assert.deepEqual(get({sort:'price-up'}),['A-4','A-5','A-3','A-10','A-2']);
assert.deepEqual(get({sort:'stock-up'}),['A-2','A-4','A-3','A-5','A-10']);
assert.deepEqual(get({sort:'sku'}),['A-2','A-3','A-4','A-5','A-10']);
assert.deepEqual(filterProducts(items.filter(p=>p.isActive),{sort:'stock-down',query:'',low:2,high:12}).map(p=>p.stock),[12,2,1,0]);
assert.equal(items[0].sku,'A-10');
console.log('PASS: Vietnamese search, product filters, threshold boundaries and stable ordering');

import {stockAlerts,readState} from '../src/Orders.Service/wwwroot/notifications.mjs';
const warning=products=>stockAlerts(products,{low:2,high:12}).map(p=>[p.sku,p.level]);
assert.deepEqual(warning(items),[['A-4','out'],['A-3','low'],['A-5','low'],['A-10','high']]);
assert.deepEqual(warning(items.map(p=>({...p,stock:4}))),[]);
const cache=new Map();
const storage={getItem:key=>cache.get(key),setItem:(key,value)=>cache.set(key,value)};
const seen=readState(storage,'admin');
seen.mark(['stock:p:low:1','order:1:Pending']);
assert(readState(storage,'admin').has('stock:p:low:1'));
assert(!readState(storage,'sales').has('stock:p:low:1'));
assert(!seen.has('stock:p:out:0')&&!seen.has('order:1:Accepted'));
seen.reconcile(['order:1:Accepted']);
assert(!readState(storage,'admin').has('stock:p:low:1'));
const temporary=readState(null,'browser');
temporary.mark(['sample']);
assert(temporary.has('sample'));
console.log('PASS: sorted stock alerts, per-account read state, transitions and unavailable storage');
