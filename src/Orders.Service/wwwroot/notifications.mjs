import {collator,icon,stockLevel} from './interface.mjs';

export const levels={out:'Hết hàng',low:'Sắp hết',high:'Tồn cao',ok:'Đủ hàng',off:'Ngừng bán'};
const rank={out:0,low:1,high:2};

export function stockAlerts(products,settings){
 return products.map(p=>({...p,level:stockLevel(p,settings)}))
  .filter(p=>p.level in rank)
  .sort((a,b)=>rank[a.level]-rank[b.level]||
   (a.level==='high'?b.stock-a.stock:a.stock-b.stock)||collator.compare(a.sku,b.sku));
}

// Persist opaque keys only. A different stock quantity or order state becomes unread.
export function readState(storage,userId){
 const key='stockflow:read:'+userId;
 let seen=new Set();
 function load(){
  try{
   const stored=JSON.parse(storage.getItem(key)||'[]');
   if(Array.isArray(stored))seen=new Set(stored.filter(x=>typeof x==='string'));
  }catch{/* Read state stays in memory if browser storage is unavailable. */}
 }
 function save(){
  try{storage.setItem(key,JSON.stringify([...seen]));}catch{/* Memory fallback. */}
 }
 load();
 return {
  key,load,has:id=>seen.has(id),
  mark(ids){for(const id of ids)seen.add(id);save();},
  reconcile(ids){
   const active=new Set(ids);
   const size=seen.size;
   for(const id of seen)if(!active.has(id))seen.delete(id);
   if(size!==seen.size)save();
  }
 };
}

export function notifications({$,node,button,labels,openHistory,showOrder,navigate}){
 const panel=$('notifications'),list=$('inbox-list'),bell=$('alert-link'),counter=$('alert-count');
 const filters=[...$('inbox-filters').querySelectorAll('button')];
 let read,items=[],filter='all',last='',stockCount=null;
 function reset(userId){
  panel.hidePopover();
  filter='all';last='';items=[];stockCount=null;read=null;
  counter.hidden=true;bell.setAttribute('aria-label','Thông báo');
  list.replaceChildren();$('inbox-status').hidden=true;
  if(userId){
   let storage;
   try{storage=window.localStorage;}catch{/* Optional browser storage. */}
   read=readState(storage,userId);
   render();
  }
 }
 function visible(){
  return items.filter(x=>filter==='all'||filter===x.kind||(filter==='new'&&!read.has(x.key)));
 }
 function render(){
  const unread=items.filter(x=>!read.has(x.key)).length;
  counter.hidden=!unread;counter.textContent=unread>99?'99+':String(unread);
  bell.setAttribute('aria-label',unread?'Thông báo · '+unread+' chưa đọc':'Thông báo');
  const nav=$('nav-alerts');
  if(nav){nav.hidden=!stockCount;nav.textContent=String(stockCount||0);}
  for(const b of filters)b.setAttribute('aria-pressed',String(b.dataset.filter===filter));
  const rows=visible();
  $('read-all').disabled=!rows.some(x=>!read.has(x.key));
  const scroll=list.scrollTop;
  list.replaceChildren();
  for(const row of rows){
   const link=button('','inbox-item'+(read.has(row.key)?'':' unread'),()=>{
    read.mark([row.key]);panel.hidePopover();render();
    if(row.kind==='order')showOrder(row.id);
    else openHistory(row.product);
   });
   const mark=node('span','inbox-icon '+row.tone);
   mark.append(icon(row.kind==='order'?'orders':'products'));
   const copy=node('span','inbox-copy');
   copy.append(node('strong','',row.title),node('small','',row.subtitle));
   link.append(mark,copy);list.append(link);
  }
  if(!rows.length)list.append(node('p','empty',filter==='new'?'Bạn đã đọc hết thông báo.':'Chưa có thông báo.'));
  list.scrollTop=scroll;
 }
 function update(products,summary){
  if(!read)return;
  const active=products&&summary?.inventory?stockAlerts(products,summary.inventory.settings):null;
  const recent=summary?.orders.recent||[];
  stockCount=active?.length??null;
  const state=JSON.stringify([active?.map(p=>[p.id,p.name,p.sku,p.stock,p.unit,p.level]),recent,!!summary]);
  if(last===state)return;
  last=state;
  const stock=(active||[]).map(p=>({
   key:'stock:'+p.id+':'+p.level+':'+p.stock,kind:'stock',tone:p.level,product:p,
   title:levels[p.level]+' · '+p.name,
   subtitle:p.sku+' · '+(p.stock?'Còn '+p.stock.toLocaleString('vi-VN')+' '+p.unit.toLocaleLowerCase('vi-VN'):'Cần nhập thêm')
  }));
  const orders=recent.map(o=>({
   key:'order:'+o.id+':'+o.status,kind:'order',id:o.id,tone:o.status,
   title:'Đơn #'+o.id.slice(0,8).toUpperCase()+' · '+labels[o.status],
   subtitle:new Date(o.updatedAt).toLocaleString('vi-VN',{hour:'2-digit',minute:'2-digit',day:'2-digit',month:'2-digit',year:'numeric'})
  }));
  items=[...stock.filter(x=>x.tone==='out'),...orders,...stock.filter(x=>x.tone!=='out')];
  if(active)read.reconcile(items.map(x=>x.key));
  items.sort((a,b)=>Number(read.has(a.key))-Number(read.has(b.key)));
  $('inbox-status').hidden=!!active;
  $('inbox-status').textContent=summary?'Chưa lấy được cảnh báo tồn kho.':'Không thể cập nhật thông báo.';
  render();
 }
 for(const b of filters)b.onclick=()=>{filter=b.dataset.filter;render();list.scrollTop=0;};
 $('read-all').onclick=()=>{read.mark(visible().map(r=>r.key));render();};
 $('open-alerts').onclick=()=>{panel.hidePopover();navigate('alerts');};
 window.addEventListener('storage',e=>{if(read&&e.key===read.key){read.load();render();}});
 return {reset,update};
}
