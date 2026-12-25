import { warehouseDraft } from './draft-store.mjs';
import {levels,stockAlerts} from './notifications.mjs';
import {icon,initControls,fold,collator,stockLevel} from './interface.mjs';
import { exportSheet, stockBalance } from './statistics.mjs';
import { dayKey, rangeFor, trendBuckets, trendChart } from './trends.mjs';
import { stockReceipt, orderReceipt, printReceipt } from './receipts.mjs';

const menu=[
 ['Điều hành',[
  ['dashboard','Tổng quan','Tình hình kinh doanh và tồn kho hiện tại.'],
  ['alerts','Cảnh báo tồn kho','Theo dõi sản phẩm hết hàng, sắp hết và tồn cao.']]],
 ['Quản lý hàng hóa',[
  ['products','Sản phẩm','Thông tin, hình ảnh và giá bán của từng mã hàng.'],
  ['category','Danh mục sản phẩm','Phân nhóm hàng hóa để tìm kiếm và kiểm soát tồn kho.','stock'],
  ['supplier','Nhà cung cấp','Thông tin liên hệ và lịch sử nhập hàng.','stock']]],
 ['Quản lý kho',[
  ['stock','Tồn kho','Số lượng và giá trị quy đổi theo giá bán niêm yết.'],
  ['in','Nhập kho','Lập phiếu nhập nhiều mặt hàng theo nhà cung cấp.','stock'],
  ['out','Xuất kho','Đơn được chấp nhận đã tự trừ kho. Chỉ lập phiếu riêng cho các lần xuất khác.','stock'],
  ['count','Kiểm kê kho','Đối chiếu số đếm thực tế với số lượng trên hệ thống.','stock'],
  ['ledger','Lịch sử biến động','Truy vết nhập, xuất, điều chỉnh và hoàn hàng theo từng mã.','stock']]],
 ['Quản lý bán hàng',[
  ['create','Tạo đơn hàng','Chọn sản phẩm, kiểm tra số lượng và xác nhận khách hàng.','sell'],
  ['orders','Danh sách đơn hàng','Tra cứu kết quả xử lý, chi tiết và lịch sử từng đơn.'],
  ['customer','Khách hàng','Quản lý thông tin liên hệ và các đơn gắn với hồ sơ.','sell']]],
 ['Thống kê',[
  ['balance','Nhập – xuất – tồn','Tổng hợp biến động theo ngày và đối chiếu tồn cuối kỳ.','stock'],
  ['sales','Thống kê đơn hàng','Phân tích các đơn theo ngày tạo và trạng thái hiện tại.']]],
 ['Hệ thống',[
  ['staff','Quản lý nhân viên','Phân quyền, đặt lại mật khẩu và kiểm soát truy cập.','admin'],
  ['activity','Nhật ký hoạt động','250 hoạt động gần nhất từ đơn hàng và kho.','admin'],
  ['services','Trạng thái dịch vụ','Theo dõi kết nối, thời gian phản hồi và đơn cần xử lý lại.','admin'],
  ['traces','Truy vết giao dịch','Tìm theo mã đơn hoặc mã truy vết. Chọn một lượt gọi để xem các bước liên quan.','admin'],
 ['recovery','Đơn cần xử lý','Theo dõi lỗi, kiểm tra các đơn chờ quá một phút và yêu cầu xử lý lại.','admin'],
 ['reconciliation','Đối soát giao dịch','So sánh đơn với biên nhận trừ, hoàn hàng và từng biến động trong kho.','admin'],
 ['settings','Cài đặt','Tên cửa hàng và ngưỡng cảnh báo dùng chung.','admin']]]
];
const kinds={initial:'Tồn ban đầu',adjust:'Điều chỉnh',in:'Nhập kho',out:'Xuất riêng',count:'Kiểm kê',sale:'Bán hàng',return:'Hoàn hàng'};
const date=ms=>new Date(ms).toLocaleString('vi-VN');
const short=id=>'#'+id.slice(0,8).toUpperCase();
const number=n=>n.toLocaleString('vi-VN');
const sum=(items,fn)=>items.reduce((a,x)=>a+fn(x),0);
const signed=n=>(n>0?'+':'')+number(n);
const defaults={name:'Stockflow',low:10,high:100};

export function createWorkspace({$,node,button,api,labels,money,roleNames,notice,showOrder,openHistory,refresh,user,products,renderProducts,renderCart,canStock,canSell,setCustomer,getCustomer}){
 let stockState=null,stockSnapshot='',loadFailed=false;
 const area=$('workspace-view'),actions=$('page-actions'),dialog=$('action-dialog'),nav=$('navigation');
 let active='',generation=0,entries=[],settings=defaults,pages=new Map(),overviewTime=0;
 const group=(cls,...children)=>{const div=node('div',cls);div.append(...children);return div;};
 const badge=(text,cls='')=>node('span','badge '+cls,text);
 const edit=(text,fn)=>button(text,'text-button',fn);
 const orderLink=id=>edit(short(id),()=>showOrder(id));
 const save=(path,body,method='POST')=>api(path,{method,body:JSON.stringify(body)});
 const byKind=k=>entries.filter(x=>x.kind===k);
 const category=p=>entries.find(x=>x.id===p.categoryId)?.name||'';
 const failure=e=>notice(e.message,true);
 const setSettings=value=>{settings=value;$('store-name').textContent=value.name;};
 const closeMenu=initControls($,navigate);
 function printButton(label,getReceipt){
  const control=button(label,'secondary',()=>printReceipt(settings.name,getReceipt()));
  control.prepend(icon('print'));return control;
 }
 const printOrder=o=>printButton('In đơn hàng',()=>orderReceipt(o,products(),labels[o.status]));
 function exportButton(){
  const control=button('Xuất Excel','secondary');
  control.prepend(icon('download'));control.disabled=true;return control;
 }
 function start(){
  nav.replaceChildren();pages.clear();setSettings(defaults);
  for(const [title,items] of menu){
   const section=node('details'),summary=node('summary');
   summary.append(title);section.append(summary);
   section.open=true;
   for(const [id,name,hint,access] of items){
    if(access==='admin'&&user().role!=='Admin'||access==='stock'&&!canStock()||access==='sell'&&!canSell())continue;
    const b=button(name,'',()=>{ $('notice').hidden=true;navigate(id); });
    b.dataset.view=id;b.title=name;b.setAttribute('aria-label',name);b.prepend(icon(id));
    if(id==='alerts'){const count=node('span','nav-alert');count.id='nav-alerts';count.hidden=true;b.append(count);}
    if(id==='orders'){const n=node('span','','0');n.id='order-count';b.append(n);}
    pages.set(id,{title,name,hint,b});section.append(b);
   }
   if(section.children.length>1)nav.append(section);
  }
  navigate(location.hash.slice(1)||'dashboard',true);
 }
 function clear(){
  stockState=null;stockSnapshot='';loadFailed=false;
  closeMenu();generation++;active='';pages.clear();entries=[];settings=defaults;overviewTime=0;
  for(const el of [area,nav,dialog,$('overview'),$('customer-select'),$('order-detail'),$('order-rows'),$('product-rows')])el.replaceChildren();
  $('search').value='';history.replaceState(null,'',location.pathname);
 }
 window.addEventListener('hashchange',()=>{if(user())navigate(location.hash.slice(1),true);});
 function navigate(id,replace=false){
  if(!pages.has(id)){
   if(menu.some(([,items])=>items.some(([key])=>key===id)))notice('Tài khoản của bạn không có quyền mở trang này.',true);
   id='dashboard';
  }
  loadFailed=false;
  if(id!==active){stockState=null;stockSnapshot='';}
  if(id!==active&&active)document.querySelectorAll('dialog[open]').forEach(d=>d.close());
  active=id;const token=++generation;
  if(location.hash!=='#'+id)history[replace?'replaceState':'pushState'](null,'','#'+id);
  const {name,hint,title,b}=pages.get(id);
  const fromDrawer=$('app-root').classList.contains('drawer-open');
  $('crumb').textContent=$('page-title').textContent=name;
  $('subtitle').textContent=id==='dashboard'?'Hoạt động kho và đơn hàng · '+new Date().toLocaleDateString('vi-VN',{day:'2-digit',month:'2-digit',year:'numeric'}):hint;
  document.querySelector('.breadcrumb').textContent=title;
  $('refresh-dashboard').hidden=id!=='dashboard';
  document.title=name+' · Stockflow';
  for(const item of pages.values()){
   item.b.classList.toggle('active',item.b===b);
   if(item.b===b)item.b.setAttribute('aria-current','page');else item.b.removeAttribute('aria-current');
  }
  b.parentElement.open=true;closeMenu();if(fromDrawer)$('page-title').focus({preventScroll:true});
  if(b.offsetParent)b.scrollIntoView({block:'nearest'});
  for(const view of ['products','orders','dashboard'])$(view+'-view').hidden=id!==view&&!(view==='products'&&id==='create');
  $('cart-panel').hidden=id!=='create';$('products-view').classList.toggle('without-cart',id!=='create');
  $('new-product').hidden=id!=='products'||!canStock();
  document.querySelector('.stats').hidden=id!=='dashboard';
  area.hidden=['dashboard','products','orders','create'].includes(id);
  area.replaceChildren(node('p','busy','Đang tải dữ liệu…'));actions.replaceChildren();
  if(!area.hidden){
   const reload=button('Làm mới','secondary',()=>navigate(id));reload.prepend(icon('refresh'));actions.append(reload);
  }
  if(['dashboard','orders','products'].includes(id)&&canSell())actions.append(button('＋ Tạo đơn hàng',id==='products'?'secondary':'primary',()=>navigate('create')));
  if(id==='products'||id==='create'){
   $('search').value='';$('product-level').value='';$('product-sort').value='sku';
   $('search').oninput();renderCart();
  }
  if(id==='dashboard')overview();
  window.scrollTo(0,0);
  load(id,token).catch(e=>{
   if(token!==generation)return;
   loadFailed=true;
   if(area.hidden)failure(e);
   else area.replaceChildren(group('panel pad',node('p','form-error',e.message),button('Thử lại','secondary',()=>navigate(id))));
  });
 }
 async function load(id,token){
  const requests={recovery:'/system/recovery',reconciliation:'/system/reconciliation',traces:'/system/traces',staff:'/staff',activity:'/activity',services:'/services',customer:'/customers',create:'/customers'};
  const t=performance.now();
  const data=requests[id]?await api(requests[id]):null;
  if(token!==generation)return;
  if(id==='recovery')return recovery(data);
  if(id==='reconciliation')return reconciliation(data);
  if(id==='traces')return traces(data);
  if(id==='services')return services(data,performance.now()-t);
  if(id==='activity')return activity(data);
  if(id==='staff')return staff(data);
  if(id==='customer')return directory(id,data);
  if(id==='orders')return;
  if(['balance','sales'].includes(id))return statistics(id);
  if(id==='create')customers(data);
  if(['in','out','ledger','count'].includes(id)){
   try{
    const rows=await ledger();if(token===generation)movements(id,rows);
   }catch(e){
    if(token!==generation)return;
    loadFailed=true;area.replaceChildren(node('p','sync-warning',e.message));
   }
   if(token===generation)showUnconfirmed();
   return;
  }
  const [directoryData,items]=await Promise.all([api('/directory'),['category','stock','alerts'].includes(id)?api('/products'):null]);
  if(token!==generation)return;
  entries=directoryData.entries;setSettings(directoryData.settings);
  if(id==='products'||id==='create')renderProducts();
  if(id==='stock'||id==='alerts')stock(id,items);
  if(id==='settings')preferences();
  if(id==='category'||id==='supplier')directory(id,byKind(id),items);
 }
 function recovered(){
  if(loadFailed&&active&&!dialog.open)navigate(active,true);
  else if(active==='dashboard')overview();
 }
 function snapshot(items){
  return JSON.stringify([settings.low,settings.high,items.map(p=>[p.id,p.version,p.stock,p.isActive])]);
 }
 function synced(items){
  if(stockState&&['alerts','stock'].includes(active)&&!loadFailed&&stockSnapshot!==snapshot(items))stock(active,items);
  if(active==='dashboard'&&Date.now()-overviewTime>15000)overview();
 }
 function customers(data){
  const select=$('customer-select');
  select.replaceChildren(new Option('Khách lẻ · nhập tên',''),...data.map(x=>new Option([x.name,x.phone].filter(Boolean).join(' · '),x.id)));
  select.value=getCustomer();
  select.onchange=()=>{ $('customer').value=data.find(x=>x.id===select.value)?.name||'';setCustomer(select.value); };
 }
 function thumbnail(p){
  if(!p.hasImage)return group('product-icon',icon('products'));
  const img=node('img','product-icon');img.alt='';img.loading='lazy';img.src='/products/'+p.id+'/image?v='+p.version;return img;
 }
 function field(parent,title,value='',opt={}){
  const label=node('label','field',title);
  const input=node(opt.options?'select':'input');
  if(opt.options)for(const [key,text] of opt.options)input.append(new Option(text,key));
  else input.type=opt.type||'text';
  input.required=!opt.optional;
  for(const k of ['min','max','minLength','maxLength','accept','autocomplete','placeholder','disabled'])if(opt[k]!=null)input[k]=opt[k];
  if(input.type!=='file')input.value=value??'';
  label.append(input);parent.append(label);return input;
 }
 function metadata(prefix,p={}){
  const form=$(prefix+'-form');form.querySelector('.metadata')?.remove();
  const box=group('metadata');form.querySelector('.form-error').before(box);
  const categories=byKind('category').map(c=>[c.id,c.name]);
  if(p.categoryId&&!category(p))categories.push([p.categoryId,'Giữ danh mục hiện tại']);
  field(box,'Danh mục',p.categoryId||'',{options:[['','Chưa phân loại'],...categories],optional:true}).id=prefix+'-group';
  field(box,'Đơn vị tính',p.unit||'Cái',{maxLength:24}).id=prefix+'-unit';
  field(box,'Ảnh sản phẩm',null,{type:'file',accept:'image/png,image/jpeg,image/webp',optional:true}).id=prefix+'-photo';
  if(p.hasImage){const label=node('label','checkbox-label'),remove=node('input');remove.type='checkbox';remove.id=prefix+'-remove';label.append(remove,'Xóa ảnh hiện tại');box.append(label);}
 }
 async function readMetadata(prefix){
  const result={unit:$(prefix+'-unit').value,categoryId:$(prefix+'-group').value};
  const file=$(prefix+'-photo').files[0];
  if($(prefix+'-remove')?.checked)result.image='';
  if(file){
   if(file.size>8000000||!['image/jpeg','image/png','image/webp'].includes(file.type))throw Error('Chọn ảnh JPEG, PNG hoặc WebP tối đa 8 MB.');
   const img=await createImageBitmap(file);
   const canvas=node('canvas'),r=Math.min(1,220/Math.max(img.width,img.height));
   canvas.width=Math.max(1,Math.round(img.width*r));canvas.height=Math.max(1,Math.round(img.height*r));
   const ctx=canvas.getContext('2d');ctx.fillStyle='#fff';ctx.fillRect(0,0,canvas.width,canvas.height);
   ctx.drawImage(img,0,0,canvas.width,canvas.height);img.close();result.image=canvas.toDataURL('image/jpeg',0.78);
  }
  return result;
 }
 function table(headers,rows,empty='Chưa có dữ liệu.'){
  const t=node('table','data-grid'),head=t.createTHead().insertRow(),body=t.createTBody();
  for(const h of headers)head.append(node('th','',h));
  for(const row of rows){
   const tr=body.insertRow();
   row.forEach((value,index)=>{
    const td=tr.insertCell();td.dataset.label=headers[index];td.append(value==null||value===''?'—':value);
   });
  }
  if(!rows.length){const td=body.insertRow().insertCell();td.colSpan=headers.length;td.className='empty';td.textContent=empty;}
  return group('table-scroll',t);
 }
 function grid(title,headers,rows,cells,extra=null,onFilter=null,filters=null){
  const query=node('input');query.type='search';query.placeholder='Tìm kiếm…';query.setAttribute('aria-label','Tìm trong '+title);
  const controls=filters?.controls||group('actions');controls.append(query);
  const count=node('span','muted'),body=group(''),pageLabel=node('span');
  let page=filters?.page||1;
  const prev=button('Trước','secondary',()=>{page--;draw();}),next=button('Sau','secondary',()=>{page++;draw();});
  const sort=node('select');
  sort.setAttribute('aria-label','Sắp xếp '+title);
  sort.append(new Option('Thứ tự mặc định',''));
  const fields=[
   ['createdAt','Thời gian'],['name','Tên'],['username','Tài khoản'],['sku','SKU'],
   ['customerName','Khách hàng'],['stock','Tồn kho'],['delta','Biến động'],
   ['actor','Người ghi'],['orderCount','Số đơn'],['close','Cuối kỳ'],['incoming','Nhập'],['outgoing','Xuất'],['totalVnd','Giá trị']
  ];
  for(const [key,label] of fields){
   if(!rows.length||!(key in rows[0]))continue;
   for(const dir of [1,-1])sort.append(new Option(label+(dir===1?' ↑':' ↓'),key+'|'+dir));
  }
  if(sort.options.length>1)controls.append(sort);
  function draw(changed=false){
   const q=fold(query.value);
   const matches=rows.filter(r=>{
    if(extra?.select.value&&extra.key(r)!==extra.select.value)return false;
    if(!q)return true;
    if(filters)return fold(filters.search(r).join(' ')).includes(q);
    return fold([...Object.values(r),kinds[r.kind]||'',labels[r.status]||'',r.createdAt?date(r.createdAt):''].join(' ')).includes(q);
   });
   if(sort.value){
    const [key,dir]=sort.value.split('|');
    matches.sort((a,b)=>Number(dir)*(typeof a[key]==='number'?a[key]-b[key]:collator.compare(a[key],b[key])));
   }
   if(changed&&filters)Object.assign(filters,{text:query.value,option:extra.select.value,sort:sort.value});
   if(changed&&onFilter)onFilter(matches,[extra?.select.value?extra.select.selectedOptions[0].text:'',query.value.trim()].filter(Boolean));
   const pages=Math.max(1,Math.ceil(matches.length/12));
   page=Math.min(page,pages);
   if(filters)filters.page=page;
   count.textContent=number(matches.length)+' kết quả';pageLabel.textContent=page+' / '+pages;
   prev.disabled=page<=1;next.disabled=page>=pages;
   body.replaceChildren(table(headers,matches.slice((page-1)*12,page*12).map(cells),q?'Không tìm thấy kết quả phù hợp.':'Chưa có dữ liệu trong mục này.'));
  }
  sort.onchange=query.oninput=()=>{page=1;draw(true);};
  if(extra){controls.prepend(extra.select);extra.select.onchange=query.oninput;}
  if(filters){
   query.value=filters.text||'';
   for(const [select,value] of [[sort,filters.sort],[extra.select,filters.option]])
    if(value&&[...select.options].some(o=>o.value===value))select.value=value;
  }
  draw(true);
  return group('panel',group('panel-toolbar',group('',node('h2','',title),count),filters?.controls?'':controls),body,group('pagination',prev,pageLabel,next));
 }
 function selector(title,options,key){
  const select=node('select');select.setAttribute('aria-label',title);select.append(new Option(title,''));
  for(const [k,name] of Object.entries(options))select.append(new Option(name,k));
  return {select,key};
 }
 function metrics(...pairs){
  return group('metrics',...pairs.map(([k,v])=>group('metric',node('span','',k),node('strong','',typeof v==='number'?number(v):v))));
 }
 function modal(title,wide=false){
  const heading=node('h2','',title);heading.id='action-title';
  const body=group('modal-body');dialog.className=wide?'wide-dialog':'';
  dialog.replaceChildren(group('dialog-heading',heading,button('×','',()=>dialog.close(),'Đóng')),body);
  dialog.showModal();return body;
 }
 function formDialog(title,build,submitText='Lưu thay đổi',wide=false){
  const epoch=generation,body=modal(title,wide),form=node('form'),error=node('p','form-error'),submit=node('button','primary full',submitText);
  const handle=build(form);error.setAttribute('role','alert');form.append(error,submit);body.append(form);
  const close=dialog.querySelector('button');dialog.oncancel=e=>{if(submit.disabled)e.preventDefault();};
  form.onsubmit=async e=>{
   e.preventDefault();if(submit.disabled)return;submit.setAttribute('aria-busy','true');submit.disabled=close.disabled=true;error.textContent='';
   try{
    const message=await handle();
    if(!user()||epoch!==generation)return;
    dialog.close();notice(message||'Đã lưu thay đổi.');navigate(active);await refresh(true);
   }catch(err){error.textContent=err.message;}
   finally{submit.removeAttribute('aria-busy');submit.disabled=close.disabled=false;}
  };
  form.querySelector('input:not([disabled]),select')?.focus();
 }
 dialog.addEventListener('close',()=>{if(!dialog.open){dialog.oncancel=null;dialog.replaceChildren();}});
 function cancel(order){
  $('order-dialog').close();
  formDialog('Hủy đơn '+short(order.id),form=>{
   form.append(node('p','muted','Hoàn toàn bộ số lượng của đơn vào kho. Không thể khôi phục đơn đã hủy.'));
   const reason=field(form,'Lý do hủy','',{minLength:3,maxLength:200});
   return async()=>{
    const result=await save('/orders/'+order.id+'/cancel',{reason:reason.value});
    return result.nextAttemptAt<0?result.reason:result.status==='Cancelled'?'Đã hủy đơn và hoàn kho.':'Đã ghi nhận hủy đơn. Hệ thống sẽ tự thử lại khi kho sẵn sàng.';
   };
  },'Xác nhận hủy và hoàn kho');
 }
 function directory(kind,rows,items=[]){
  const supplier=kind==='supplier',customer=kind==='customer',title={supplier:'nhà cung cấp',category:'danh mục',customer:'khách hàng'}[kind];
  function open(row={}){
   formDialog((row.id?'Sửa ':'Thêm ')+title,form=>{
    const name=field(form,'Tên '+title,row.name,{minLength:2,maxLength:100});
    const contact=kind==='category'?null:field(form,customer?'Số điện thoại':'Liên hệ',row.phone||row.contact,{optional:true,maxLength:customer?40:100});
    const address=contact&&field(form,'Địa chỉ',row.address,{optional:true,maxLength:200});
    return async()=>{await save((customer?'/customers':'/directory')+(row.id?'/'+row.id:''),{
     name:name.value,kind:customer?undefined:kind,[customer?'phone':'contact']:contact?.value,address:address?.value
    },row.id?'PATCH':'POST');};
   });
  }
  async function historyOf(r){
   const token=generation;
   try{
    const list=customer?await api('/customers/'+r.id+'/orders'):(await ledger()).filter(x=>x.supplierId===r.id);
    if(token!==generation)return;
    const box=modal(r.name,true);
    box.append(customer?grid('Đơn hàng',['Mã đơn','Thời gian','Trạng thái','Giá trị'],list,o=>[orderLink(o.id),date(o.createdAt),badge(labels[o.status],o.status),o.status==='Accepted'?money(o.totalVnd):'—']):
     grid('Các lần nhập',['Phiếu','Ngày nhập','Sản phẩm','Số lượng','Đơn giá'],list,m=>[short(m.documentId),date(m.createdAt),m.name,m.delta,money(m.unitCost)]));
   }catch(e){failure(e);}
  }
  actions.append(button('＋ Thêm '+title,'primary',()=>open()));
  area.replaceChildren(grid(pages.get(kind).name,kind==='category'?['Tên danh mục','Số sản phẩm','Tổng tồn','Thao tác']:['Tên',customer?'Điện thoại':'Liên hệ','Địa chỉ','Lịch sử','Thao tác'],rows,r=>{
   const change=edit('Chỉnh sửa',()=>open(r));
   if(kind==='category'){
    const linked=items.filter(x=>x.categoryId===r.id);
    return [r.name,linked.length,sum(linked,x=>x.stock),change];
   }
   return [r.name,r.phone||r.contact,r.address,edit(customer?r.orderCount+' đơn hàng':'Lịch sử nhập',()=>historyOf(r)),change];
  }));
 }
 function stock(id,items){
  const alert=id==='alerts';
  stockSnapshot=snapshot(items);
  stockState??={search:p=>[p.name,p.sku,p.category,levels[p.level]]};
  const data=items.map(p=>({...p,category:category(p)}));
  const rows=alert?stockAlerts(data,settings):data.map(p=>({...p,level:stockLevel(p,settings)}));
  const filter=selector('Tất cả mức tồn',alert?{out:levels.out,low:levels.low,high:levels.high}:levels,p=>p.level);
  const cards=group('metrics alert-metrics');
  if(alert){
   for(const [key,hint] of [['out','Tồn bằng 0'],['low','Còn 1 – '+number(settings.low)],['high','Từ '+number(settings.high)+' trở lên']]){
    const control=button('','metric '+key,()=>{
     filter.select.value=filter.select.value===key?'':key;
     filter.select.onchange();
    });
    control.dataset.level=key;
    control.append(node('span','',levels[key]),node('strong','',number(rows.filter(p=>p.level===key).length)),node('small','',hint));
    cards.append(control);
   }
  }
  const stats=alert?cards:metrics(['Mã sản phẩm',items.length],['Tổng lượng tồn',sum(items,x=>x.stock)],['Giá trị niêm yết',money(sum(items,x=>x.stock*x.priceVnd))]);
  const columns=['Sản phẩm','Danh mục','Tồn','Trạng thái','Giá trị','Thao tác'];
  const details=grid(alert?'Sản phẩm cần chú ý':'Tồn kho hiện tại',columns,rows,p=>[
   group('name-cell',thumbnail(p),group('',p.name,node('small','',p.sku))),p.category,number(p.stock)+' '+p.unit,badge(levels[p.level],p.level),
   money(p.stock*p.priceVnd),group('actions',edit('Lịch sử',()=>openHistory(p)),...(alert&&canStock()&&p.level!=='high'?[edit('Nhập hàng',()=>documentForm('in',p.id))]:[]))
  ],filter,()=>{
   for(const card of cards.children)card.setAttribute('aria-pressed',String(card.dataset.level===filter.select.value));
  },stockState);
  area.replaceChildren(stats,details);
 }
 async function ledger(from=0){
  const all=[],until=Date.now()+1;
  for(let page=1;;page++){
   const slice=await api('/warehouse/ledger?from='+from+'&until='+until+'&page='+page);
   all.push(...slice);if(slice.length<500)return all;
  }
 }
 function movements(id,all){
  const rows=all.filter(m=>id==='ledger'||m.kind===id||(id==='out'&&m.kind==='sale')||(id==='in'&&m.kind==='return'));
  const title={in:'nhập kho',out:'xuất kho',count:'kiểm kê'}[id];
  if(title)actions.append(button('＋ Lập phiếu '+title,'primary',()=>documentForm(id)));
  const download=exportButton();actions.append(download);
  function prepareExport(matches,filters){
   download.disabled=!matches.length;
   download.onclick=()=>exportSheet(id+'-'+dayKey(new Date()),[
    ['Ngày giờ','Nghiệp vụ','Chứng từ','SKU','Sản phẩm','Biến động','Nhà cung cấp','Giá nhập (₫)','Nội dung','Người ghi'],
    ...matches.map(m=>[date(m.createdAt),kinds[m.kind],m.orderId||m.documentId,m.sku,m.name,m.delta,
     m.supplier,m.kind==='in'?m.unitCost:'',m.kind==='sale'?'Xuất theo đơn':m.reason,m.actor])
   ],{heading:[pages.get(id).name,...filters].join(' · ')});
  }
  function showDocument(row){
   const lines=all.filter(x=>x.documentId===row.documentId);
   const box=modal(kinds[row.kind]+' · '+short(row.documentId),true);
   box.append(node('p','muted',[date(row.createdAt),row.actor,row.supplier].filter(Boolean).join(' · ')),node('p','',row.reason),
    table(['Sản phẩm','Trước','Thay đổi','Sau',...(row.kind==='in'?['Giá nhập']:[])],lines.map(x=>[x.name,x.before,signed(x.delta),x.after,...(row.kind==='in'?[money(x.unitCost)]:[])])));
   if(row.kind==='in')box.append(node('h3','','Tổng tiền nhập · '+money(sum(lines,x=>x.unitCost*x.delta))));
   box.append(group('actions receipt-actions',printButton('In phiếu',()=>stockReceipt(lines))));
  }
  function reference(m){
   if(m.orderId)return group('actions',orderLink(m.orderId),edit('In phiếu',()=>{
    const lines=all.filter(x=>x.orderId===m.orderId&&x.kind===m.kind);
    printReceipt(settings.name,stockReceipt(lines));
   }));
   return ['count','in','out'].includes(m.kind)?edit(short(m.documentId),()=>showDocument(m)):'';
  }
  area.replaceChildren(grid(title?'Chi tiết các lần '+title:'Sổ kho',['Thời gian','Chứng từ','Sản phẩm','Biến động','Nội dung','Người ghi'],rows,m=>[
   date(m.createdAt),group('',kinds[m.kind],reference(m)),
   group('',m.name,node('small','',m.sku)),group('',badge(signed(m.delta),m.delta<0?'out':''),['in','out','count'].includes(m.kind)?node('small','',m.before+' → '+m.after):''),
   group('',m.kind==='initial'?kinds.initial:m.kind==='sale'?'Xuất theo đơn':m.reason,m.supplier?node('small','',m.supplier+' · '+money(m.unitCost)):''),m.actor
  ],selector('Tất cả nghiệp vụ',Object.fromEntries([...new Set(rows.map(r=>r.kind))].map(k=>[k,kinds[k]])),r=>r.kind),prepareExport));
 }
 function warehouseStore(){
  return warehouseDraft(window.localStorage,user().id);
 }
 function showUnconfirmed(){
  const store=warehouseStore(),pending=store.read();
  if(!pending)return;
  const retry=button('Xem phiếu và thử lại','secondary',()=>reviewDocument(store,pending));
  area.prepend(group('panel pad',group('panel-toolbar',node('h2','','Phiếu chưa xác nhận · '+short(pending.id)),retry),
   node('p','muted',kinds[pending.kind]+' · '+pending.lines.length+' mặt hàng. Gửi lại đúng mã để tránh ghi trùng.')));
 }
 function reviewDocument(store,pending){
  formDialog('Kiểm tra phiếu '+short(pending.id),form=>{
   form.append(node('p','',kinds[pending.kind]+' · '+pending.reason),table(['Sản phẩm','Số lượng'],pending.lines.map(l=>[
    products().find(p=>p.id===l.productId)?.name||l.productId,l.quantity])),
    node('p','muted','Nếu kho chưa nhận phiếu, thao tác này sẽ ghi phiếu gốc. Nếu đã nhận, số lượng sẽ giữ nguyên.'));
   return async()=>{
    try{return await sendDocument(store,pending);}
    catch(error){
     if([400,404,409,413].includes(error.status)&&form.isConnected){
      dialog.close();navigate(active);notice(error.message,true);
     }
     throw error;
    }
   };
  },'Gửi lại phiếu gốc',true);
 }
 async function sendDocument(store,body){
  const result=await store.submit(body,payload=>save('/warehouse/documents',payload));
  return 'Đã ghi phiếu '+short(result.id)+(result.replayed?' · Phiếu đã lưu trước đó, số lượng giữ nguyên.':'.');
 }
 async function documentForm(kind,initial=''){
  const token=generation;
  try{
   const store=warehouseStore(),existing=store.read();
   if(existing){reviewDocument(store,existing);return;}
   const [items,dir]=await Promise.all([api('/products'),api('/directory')]);if(token!==generation)return;
   if(!items.length)throw Error('Thêm sản phẩm trước khi lập phiếu.');
   const count=kind==='count',incoming=kind==='in';
   const title={in:'Phiếu nhập kho',out:'Phiếu xuất kho',count:'Phiếu kiểm kê'}[kind];
   formDialog(title,form=>{
    const id=crypto.randomUUID(),lines=group('doc-lines'),summary=node('p','doc-summary'),rows=new Map();
    const supplier=incoming&&field(form,'Nhà cung cấp','',{optional:true,options:[['','Không chỉ định'],...dir.entries.filter(x=>x.kind==='supplier').map(x=>[x.id,x.name])]});
    const reason=field(form,'Lý do / ghi chú','',{minLength:3,maxLength:200});
    const options=items.map(p=>[p.id,p.sku+' · '+p.name]);
    function preview(){
     let total=0,delta=0;
     for(const {select,qty,cost,info} of rows.values()){
      const p=items.find(x=>x.id===select.value),n=Number(qty.value);
      const change=count?n-p.stock:incoming?n:-n;
      total+=n*Number(cost.value||0);delta+=change;
      info.textContent='Tồn '+p.stock+' → '+(qty.value===''?'…':(p.stock+change)+' ('+signed(change)+')');
     }
     summary.textContent=rows.size+' mặt hàng · '+(incoming?'Tiền nhập '+money(total):'Chênh lệch '+signed(delta));
     add.disabled=rows.size>=Math.min(50,items.length);
    }
    function addRow(first=''){
     const product=items.find(p=>p.id===first)||items.find(p=>![...rows.values()].some(r=>r.select.value===p.id));
     if(!product)return;
     const line=group('doc-line'),select=field(line,'Sản phẩm',product.id,{options});
     const qty=field(line,count?'Thực đếm':'Số lượng',count?'':1,{type:'number',min:count?0:1,max:1000000000});
     const cost=incoming&&field(line,'Đơn giá nhập',0,{type:'number',min:0,max:1000000000000});
     const info=node('span','muted');
     line.append(button('×','secondary',()=>{rows.delete(line);line.remove();preview();},'Bỏ dòng'),info);
     rows.set(line,{select,qty,cost,info});lines.append(line);
     select.onchange=()=>{if(count)qty.value='';preview();};qty.oninput=preview;if(cost)cost.oninput=preview;
     preview();
    }
    const add=button('＋ Thêm dòng','secondary',()=>addRow());
    form.append(lines,group('panel-toolbar',add,summary));addRow(initial);
    return async()=>{
     if(!rows.size)throw Error('Thêm ít nhất một mặt hàng.');
     const list=[...rows.values()].map(r=>({productId:r.select.value,quantity:Number(r.qty.value),unitCost:Number(r.cost.value||0),version:items.find(x=>x.id===r.select.value).version}));
     if(new Set(list.map(r=>r.productId)).size!==list.length)throw Error('Chọn mỗi sản phẩm một lần.');
     const body={id,kind,supplierId:supplier.value||'',reason:reason.value,lines:list};
     try{return await sendDocument(store,body);}
     catch(e){
      if(store.read()?.id!==id)throw e;
      for(const control of form.querySelectorAll('input,select,button[type=button]'))control.disabled=true;
      throw Error(e.message+' Phiếu '+short(id)+' đã lưu trên trình duyệt. Thử lại với đúng mã này.');
     }
    };
   },'Ghi phiếu',true);
  }catch(e){failure(e);}
 }
 function staff(rows){
  function open(row={}){
   formDialog(row.id?'Cập nhật nhân viên':'Thêm nhân viên',form=>{
    const username=field(form,'Tài khoản',row.username,{minLength:3,maxLength:40,disabled:!!row.id,autocomplete:'off'});
    const role=field(form,'Vai trò',row.role||'Sales',{options:Object.entries(roleNames)});
    const enabled=field(form,'Truy cập',row.enabled===false?'off':'on',{options:[['on','Cho phép'],['off','Khóa tài khoản']]});
    const password=field(form,row.id?'Mật khẩu mới · bỏ trống để giữ nguyên':'Mật khẩu ban đầu','',{type:'password',optional:!!row.id,minLength:12,maxLength:128,autocomplete:'new-password'});
    form.append(node('p','muted','Mật khẩu từ 12 ký tự. Khi cập nhật, nhân viên cần đăng nhập lại.'));
    return async()=>{await save('/staff'+(row.id?'/'+row.id:''),{username:username.value,role:role.value,enabled:enabled.value==='on',password:password.value||undefined},row.id?'PATCH':'POST');};
   });
  }
  actions.append(button('＋ Thêm nhân viên','primary',()=>open()));
  area.replaceChildren(grid('Tài khoản',['Tài khoản','Vai trò','Trạng thái','Thao tác'],rows,r=>[
   r.username,roleNames[r.role],!r.enabled?badge('Đã khóa','out'):badge('Hoạt động'),
   r.id===user().id?'Bạn':edit('Cập nhật',()=>open(r))
  ],selector('Mọi vai trò',roleNames,r=>r.role)));
 }
 function preferences(){
  const form=node('form','panel pad preferences');
  const name=field(form,'Tên cửa hàng',settings.name,{minLength:2,maxLength:80});
  const low=field(form,'Sắp hết khi số lượng nhỏ hơn hoặc bằng',settings.low,{type:'number',min:1,max:999999999});
  const high=field(form,'Tồn cao khi số lượng lớn hơn hoặc bằng',settings.high,{type:'number',min:2,max:1000000000});
  const submit=node('button','primary','Lưu cài đặt'),error=node('p','form-error');
  form.append(error,submit);
  form.onsubmit=async e=>{
   e.preventDefault();submit.disabled=true;error.textContent='';
   try{
    if(+high.value<=+low.value)throw Error('Ngưỡng tồn cao phải lớn hơn ngưỡng sắp hết.');
    const next=await save('/settings',{name:name.value,low:+low.value,high:+high.value},'PATCH');
    if(!form.isConnected)return;
    setSettings(next);notice('Đã cập nhật cài đặt cửa hàng.');await refresh(true);
   }catch(e){error.textContent=e.message;}finally{submit.disabled=false;}
  };
  area.replaceChildren(form);
 }
 function activity(data){
  area.replaceChildren(grid('Hoạt động gần đây',['Thời gian','Tài khoản','Nội dung'],data.items,x=>[date(x.createdAt),x.actor,x.description]));
  if(!data.inventoryAvailable)area.prepend(node('p','sync-warning','Chưa lấy được hoạt động từ kho.'));
 }
 function recovery(rows){
  function retry(r){
   formDialog('Thử lại đơn '+short(r.id),form=>{
    form.append(node('p','',r.reason),node('p','muted','Kiểm tra nguyên nhân trước khi tiếp tục. Hệ thống dùng lại mã đơn gốc để tránh trừ hoặc hoàn kho hai lần.'));
    return async()=>{
     await save('/system/recovery/'+r.id+'/retry',{});
     return 'Đã lên lịch xử lý lại. Bấm Làm mới để kiểm tra kết quả.';
    };
   },'Yêu cầu thử lại');
  }
  const state=r=>r.paused?'paused':r.overdue?'late':'waiting';
  area.replaceChildren(metrics(['Đơn đang chờ',rows.length],['Cần can thiệp',rows.filter(r=>r.paused).length],['Chờ từ 1 phút',rows.filter(r=>r.overdue).length]),
   grid('Hàng chờ xử lý',['Đơn hàng','Bắt đầu','Trạng thái','Nguyên nhân','Số lỗi','Lần thử tới','Thao tác'],rows,r=>[
    orderLink(r.id),date(r.createdAt),group('',labels[r.status],r.paused?badge('Tạm dừng','out'):r.overdue?badge('Chờ lâu','low'):''),
    group('',r.reason,node('small','muted',r.code)),r.failures,r.paused?'Đã dừng':r.nextAttemptAt>Date.now()?date(r.nextAttemptAt):'Đến lượt',
    r.nextAttemptAt!==0?edit('Thử lại',()=>retry(r)):'Đã lên lịch'
   ],selector('Tất cả đơn chờ',{paused:'Tạm dừng',late:'Chờ lâu, tự thử lại',waiting:'Đang chờ'},state)));
 }
 function reconciliation(data){
  area.replaceChildren(metrics(['Đơn đã đọc',data.total],['Khớp dữ liệu',data.matched],['Chưa kết thúc',data.pending],['Cần kiểm tra',data.differences.length]),
   group('panel pad',node('h2','',data.differences.length?'Phát hiện chênh lệch':'Không phát hiện chênh lệch ở các đơn đã kết thúc'),
    node('p','muted','Bắt đầu lúc '+date(data.startedAt)+'. Dữ liệu hai dịch vụ được đọc lần lượt. Hãy kiểm tra lại khi giao dịch hoàn tất trước khi điều chỉnh kho.')),
   grid('Chênh lệch cần kiểm tra',['Mã đơn','Trạng thái','Nội dung'],data.differences,r=>[
    r.status==='Missing'?r.id:orderLink(r.id),labels[r.status]||'Thiếu đơn',r.reason]));
 }
 function traces(data){
  const ok=r=>r.outcome==='OK'||/^[23]/.test(r.outcome);
  const format=ms=>ms==null?'—':number(ms)+' ms';
  function details(row){
   const records=data.rows.filter(r=>r.traceId===row.traceId).reverse().sort((a,b)=>a.createdAt-b.createdAt);
   const box=modal('Các bước xử lý',true);
   box.append(node('p','trace-code','Trace ID · '+row.traceId));
   for(const step of records){
    const card=group('trace-step',group('actions',badge(step.outcome,ok(step)?'':'out'),node('strong','',step.operation),format(step.durationMs)),
     node('small','muted','Orders · '+date(step.createdAt)+' · '+step.spanId));
    if(step.inventorySpan)card.append(node('p','', '↳ Inventory · '+step.inventorySpan+' · '+format(step.inventoryMs)));
    box.append(card);
   }
  }
  const rate=data.calls?number(Math.round(10000*(data.calls-data.failures)/data.calls)/100)+'%':'—';
  const filter=selector('Tất cả kết quả',{ok:'Thành công',error:'Lỗi'},r=>ok(r)?'ok':'error');
  area.replaceChildren(metrics(['Lượt gọi gRPC',data.calls],['Thành công',rate],['Lượt lỗi',data.failures],['Độ trễ P95',format(data.p95Ms)]),
   node('p','muted','Tối đa '+number(data.capacity)+' bước gần nhất từ khi Orders khởi động. Bấm Làm mới để cập nhật.'),
   grid('Lịch sử truy vết',['Thời gian','Mã đơn','Thao tác','Kết quả','Thời lượng','Mã truy vết'],data.rows,r=>[
    date(r.createdAt),r.orderId?orderLink(r.orderId):'',r.operation,badge(r.outcome,ok(r)?'':'out'),format(r.durationMs),
    edit(r.traceId.slice(0,10)+'…',()=>details(r))],filter),
   chart('gRPC theo phút · Tổng lượt / Lỗi',data.trend.map(b=>({label:new Date(b.createdAt).toLocaleTimeString('vi-VN',{hour:'2-digit',minute:'2-digit'}),values:[b.calls,b.errors]}))),
   chart('Độ trễ trung bình theo phút (ms)',data.trend.map(b=>({label:new Date(b.createdAt).toLocaleTimeString('vi-VN',{hour:'2-digit',minute:'2-digit'}),values:[b.meanMs]}))));
 }
 function services(d,elapsed){
  const measured=[['Order API · yêu cầu hiện tại',elapsed],['Order DB · tổng hợp đơn',d.orderMs],['Inventory Service · gRPC',d.grpcMs],['Inventory DB · qua gRPC',d.inventoryMs]];
  const queue=d.orders,circuit=d.circuit;
  const state={Closed:'Cho phép gọi kho',Open:'Tạm ngắt',HalfOpen:'Thử kết nối lại'}[circuit.state];
  const detail=circuit.state==='Open'?'Có thể thử lại từ '+date(d.createdAt+circuit.retryAfterSeconds*1000):
   circuit.state==='HalfOpen'?'Chỉ cho phép một yêu cầu thử':'Lỗi kết nối liên tiếp '+circuit.consecutiveFailures+'/'+circuit.failureThreshold;
  area.replaceChildren(metrics(['Đang xác nhận',queue?.pending??'—'],['Đã thử và đang chờ',queue?.retrying??'—'],['Đang hoàn kho',queue?.cancelling??'—']),
   group('panel pad',group('panel-toolbar',node('h2','','Circuit Breaker · Kho'),badge(state,circuit.state==='Closed'?'':'out')),
    node('p','muted',detail+' · Đã chặn '+number(circuit.blockedCalls)+' lượt gọi từ khi dịch vụ đơn hàng khởi động.')),
   group('panel',group('panel-toolbar',node('h2','','Kết nối lúc '+date(d.createdAt))),
    table(['Thành phần','Kết quả','Thời gian'],measured.map(([title,ms])=>[title,ms==null?badge('Chưa xác nhận','out'):badge('Hoạt động'),ms==null?'—':ms.toFixed(2)+' ms']))),
   grid('Thay đổi từ khi khởi động dịch vụ',['Thời gian','Sự kiện'],d.changes,x=>[date(x.createdAt),x.description]));
 }
 function chart(title,bars){
  const max=Math.max(...bars.flatMap(b=>b.values),1);
  const box=group('panel chart',node('h2','',title)),plot=group('plot');
  for(const {label,values} of bars){
   const stack=group('bars');
   for(const value of values){
    const meter=node('meter');meter.min=0;meter.max=max;meter.value=value;meter.setAttribute('aria-label',label+' '+value);stack.append(meter);
   }
   plot.append(group('bar',node('span','',label),stack,node('strong','',values.map(number).join(' / '))));
  }
  box.append(bars.length?plot:node('p','muted','Không có biến động trong kỳ.'));return box;
 }
 async function overview(){
  const token=generation;overviewTime=Date.now();
  try{
   const result=await api('/orders/search?page=1&pageSize=5');
   if(token!==generation)return;
   $('overview').replaceChildren(table(['Mã đơn','Khách hàng','Trạng thái','Giá trị'],result.items.map(o=>[
    orderLink(o.id),o.customerName,badge(labels[o.status],o.status),o.status==='Accepted'?money(o.totalVnd):'—'
   ]),'Chưa có đơn hàng.'));
  }catch(e){if(token===generation)$('overview').replaceChildren(node('p','empty',e.message));}
 }
 function statistics(id){
  const sales=id==='sales',form=node('form','panel period'),results=group('report-content');
  const preset=field(form,'Khoảng thời gian','30',{options:[
   ['1','Hôm nay'],['7','7 ngày qua'],['30','30 ngày qua'],['month','Tháng này'],['previous','Tháng trước'],['custom','Tùy chọn']
  ]});
  const [a,b]=rangeFor('30');
  const start=field(form,'Từ ngày',a,{type:'date'}),end=field(form,'Đến ngày',b,{type:'date'});
  const submit=node('button','primary','Xem thống kê'),download=exportButton();
  const controls=group('report-filters actions');
  area.replaceChildren(form,results);form.append(submit,download,controls);
  const filterState={controls,search:sales?
   o=>[o.id,short(o.id),o.customerName,labels[o.status],date(o.createdAt),o.totalVnd]:
   p=>[p.sku,p.name,p.category,p.unit]};
  let metric=sales?0:-1;
  controls.onkeydown=e=>{if(e.key==='Enter'&&e.target.type==='search')e.preventDefault();};
  function invalidate(){
   download.disabled=true;download.onclick=null;controls.replaceChildren();
   results.replaceChildren(node('p','muted','Chọn Xem thống kê để áp dụng khoảng ngày mới.'));
  }
  start.oninput=end.oninput=()=>{preset.value='custom';invalidate();};
  preset.onchange=()=>{
   if(preset.value==='custom'){start.focus();return;}
   [start.value,end.value]=rangeFor(preset.value);form.requestSubmit();
  };
  form.onsubmit=async event=>{
   event.preventDefault();
   const from=new Date(start.value+'T00:00:00'),until=new Date(end.value+'T00:00:00');
   until.setDate(until.getDate()+1);
   invalidate();submit.disabled=start.disabled=end.disabled=preset.disabled=true;
   results.replaceChildren(node('p','busy','Đang tổng hợp…'));
   try{
    if(!(until>from))throw Error('Ngày kết thúc phải từ ngày bắt đầu trở đi.');
    const heading=pages.get(id).name+' · '+start.value+' — '+end.value;
    const summary=group('report-content');
    let details;
    function display(rows,stats,breakdown){
     const series=trendBuckets(from,until,rows,sales);
     const charts=group('report-charts');
     function showTrend(index){
      metric=index;
      const trend=trendChart({node,group,money},series,sales,metric,showTrend);
      charts.replaceChildren(trend,breakdown);
     }
     showTrend(metric);
     summary.replaceChildren(stats,charts);
    }
    function prepareExport(headers,lines,total,filters){
     download.disabled=!lines.length;
     download.onclick=()=>exportSheet(id+'-'+start.value+'-'+end.value,[headers,...lines],{
      heading:[heading,...filters].join(' · '),total
     });
    }
    if(sales){
     const list=await api('/orders/period?from='+from.getTime()+'&until='+until.getTime());
     const headers=['Mã đơn','Ngày tạo','Khách hàng','Trạng thái','Giá trị đã chấp nhận (₫)'];
     details=grid('Đơn theo ngày tạo',headers,list,o=>[
      orderLink(o.id),date(o.createdAt),o.customerName,badge(labels[o.status],o.status),o.status==='Accepted'?money(o.totalVnd):'—'
     ],selector('Tất cả trạng thái',labels,o=>o.status),(matches,filters)=>{
      const accepted=matches.filter(o=>o.status==='Accepted');
      const total=sum(accepted,o=>o.totalVnd);
      const stats=metrics(['Tổng đơn',matches.length],['Đã chấp nhận',accepted.length],['Giá trị đã chấp nhận',money(total)],
       ['Tỷ lệ chấp nhận',matches.length?(100*accepted.length/matches.length).toLocaleString('vi-VN',{maximumFractionDigits:1})+'%':'—']);
      const plot=chart('Số đơn theo trạng thái',Object.entries(labels).map(([k,label])=>({label,values:[matches.filter(o=>o.status===k).length]})));
      display(matches,stats,plot);
      prepareExport(headers,matches.map(o=>[o.id,date(o.createdAt),o.customerName,labels[o.status],o.status==='Accepted'?o.totalVnd:0]),
       ['Tổng cộng · '+matches.length+' đơn','','','',total],filters);
     },filterState);
    }else{
     const [before,dir]=await Promise.all([api('/products'),api('/directory')]);
     const movements=await ledger(from.getTime()),after=await api('/products');
     const categories=Object.fromEntries(dir.entries.filter(x=>x.kind==='category').map(x=>[x.id,x.name]));
     const data=stockBalance(before,after,movements,until.getTime()).map(p=>({...p,category:categories[p.categoryId]||'Chưa phân loại'}));
     const headers=['SKU','Sản phẩm','Danh mục','Đơn vị','Đầu kỳ','Nhập (+)','Xuất (−)','Cuối kỳ'];
     const line=p=>[p.sku,p.name,p.category,p.unit,p.open,p.incoming,p.outgoing,p.close];
     const filter=selector('Tất cả danh mục',{...categories,none:'Chưa phân loại'},p=>p.categoryId||'none');
     details=grid('Đối chiếu tồn kho',headers,data,line,filter,(matches,filters)=>{
      const totals=['open','incoming','outgoing','close'].map(k=>sum(matches,p=>p[k]));
      const stats=metrics(...totals.map((x,i)=>[headers[i+4],x]));
      const plot=chart('Biến động nhiều nhất · Nhập / Xuất',matches.filter(p=>p.volume).sort((a,b)=>b.volume-a.volume).slice(0,5)
       .map(p=>({label:p.sku,values:[p.incoming,p.outgoing]})));
      const ids=new Set(matches.map(p=>p.id));
      display(movements.filter(m=>ids.has(m.productId)),stats,plot);
      summary.append(node('p','muted balance-note','Nhập gồm tồn ban đầu và hoàn hàng. Xuất gồm bán hàng và xuất riêng. Kiểm kê chỉ tính phần chênh lệch.'));
      prepareExport(headers,matches.map(line),['Tổng cộng · '+matches.length+' mã','','','',...totals],filters);
     },filterState);
    }
    if(form.isConnected)results.replaceChildren(summary,details);
   }catch(e){results.replaceChildren(node('p','form-error',e.message));}
   finally{submit.disabled=start.disabled=end.disabled=preset.disabled=false;}
  };
  form.requestSubmit();
 }
 return {start,clear,printOrder,navigate,synced,recovered,overview,cancel,metadata,readMetadata,category,thumbnail,setSettings,view:()=>active,high:()=>settings.high,low:()=>settings.low};
}
