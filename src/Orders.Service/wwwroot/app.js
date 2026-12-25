import { notifications } from './notifications.mjs';
import { dashboard } from './dashboard.js';
import { filterProducts, icon } from './interface.mjs';
import { createWorkspace } from './workspace.js';
import { createDraftStorage } from './draft-store.mjs';
'use strict';
const $ = id => document.getElementById(id);
const money = value => new Intl.NumberFormat('vi-VN',{style:'currency',currency:'VND',maximumFractionDigits:0}).format(value);
const labels={Pending:'Đang xác nhận',Accepted:'Đã chấp nhận',Rejected:'Đã từ chối',Cancelling:'Đang hoàn kho',Cancelled:'Đã hủy'};
let products=[], orders=[], cart=new Map(), adjusting=null, refreshing=false, submitting=false;
let orderPage=1,orderSize=10,orderQuery='',orderStatus='',orderSort='newest',orderTotal=0,orderTotalAll=0,orderRequest=0;
let historyProduct=null,historyPage=1,historyTotal=0,historyRequest=0,historyKind='movements',focusedOrder=null;
let pendingSubmission=null,draftStorage=null,currentUser=null,csrfToken='',authEpoch=0,confirmation=null,editing=null,productPage=1;
const roleNames={Admin:'Quản trị',Warehouse:'Nhân viên kho',Sales:'Nhân viên bán hàng'};
const canCatalog=()=>canStock();
const canStock=()=>['Admin','Warehouse'].includes(currentUser?.role);
const canSell=()=>['Admin','Sales'].includes(currentUser?.role);
function node(tag,cls,text){const n=document.createElement(tag);if(cls)n.className=cls;if(text!==undefined)n.textContent=text;return n;}
let noticeTimer;
function notice(message,error=false){
 clearTimeout(noticeTimer);
 const box=$('notice');
 box.hidden=false;box.className=error?'error':'';
 const close=button('','plain',()=>box.hidden=true,'Đóng thông báo');close.append(icon('cross'));
 box.replaceChildren(icon(error?'alerts':'check'),node('span','',message),close);
 if(!error)noticeTimer=setTimeout(()=>box.hidden=true,5500);
}
function setBusy(el,busy){
 el.disabled=busy;el.setAttribute('aria-busy',String(busy));
}
const board=dashboard({$,labels,openHistory,orderFilter:status=>{
 $('order-filters').reset();$('order-status').value=status;switchView('orders');applyOrderFilters();
}});
const inbox=notifications({$,node,button,labels,openHistory,showOrder,navigate:switchView});
async function api(path,options={}){
 const method=options.method||'GET',epoch=authEpoch;
 const headers={'Content-Type':'application/json',...options.headers};
 if(method!=='GET')headers['X-CSRF-TOKEN']=csrfToken;
 if(currentUser)headers['X-Stockflow-User']=currentUser.id;
 let response,text,data;
 try{
  response=await fetch(path,{...options,headers,signal:AbortSignal.timeout(12000)});
  text=await response.text();
 }catch(e){
  throw new Error(e.name==='TimeoutError'?'Phản hồi quá chậm. Kiểm tra kết nối rồi thử lại.':'Không nhận được phản hồi. Kiểm tra kết nối rồi thử lại.');
 }
 if(epoch!==authEpoch)throw new Error('Phiên đăng nhập đã thay đổi.');
 try{data=JSON.parse(text);}catch{
  if(response.ok)throw new Error('Phản hồi không hợp lệ. Hãy tải lại dữ liệu.');
 }
 if(response.ok){
  if(data==null)throw new Error('Thiếu dữ liệu phản hồi. Hãy thử lại.');
  return data;
 }
 const fallback={400:'Kiểm tra dữ liệu đã nhập.',401:'Vui lòng đăng nhập lại.',403:'Tài khoản không có quyền thực hiện thao tác này.',
  404:'Không tìm thấy dữ liệu.',409:'Dữ liệu đã thay đổi. Hãy tải lại trước khi tiếp tục.',413:'Dữ liệu gửi lên quá lớn.',
  503:'Dịch vụ tạm thời chưa sẵn sàng. Hãy thử lại.'};
 const detail=typeof data?.title==='string'&&response.status!==500?data.title:null;
 const error=new Error(detail||fallback[response.status]||'Không thể hoàn tất yêu cầu. Vui lòng thử lại.');
 error.status=response.status;
 if(response.status===401&&currentUser){
  showLogin(detail?.includes('thẻ khác')?detail:'Phiên đăng nhập đã hết hạn hoặc quyền truy cập đã thay đổi. Vui lòng đăng nhập lại.');
 }
 throw error;
}
let customerId='';
const workspace=createWorkspace({$,node,button,api,labels,money,roleNames,notice,showOrder,openHistory,refresh,
 user:()=>currentUser, products:()=>products, renderProducts, renderCart, canStock, canSell,
 setCustomer:id=>{customerId=id;saveDraft();},getCustomer:()=>customerId});
function saveDraft(){if(!draftStorage||!canSell())return;try{draftStorage.saveDraft($('customer').value,[...cart].map(([productId,quantity])=>({productId,quantity})),customerId);$('draft-message').textContent='Đã lưu giỏ nháp trên trình duyệt này.';}catch{$('draft-message').textContent='Không thể lưu giỏ nháp. Kiểm tra quyền lưu trữ của trình duyệt.';}}
function showLogin(message=''){
 inbox.reset();workspace.clear();board.clear();document.title='Đăng nhập · Stockflow';customerId='';authEpoch++;currentUser=null;csrfToken='';draftStorage=null;focusedOrder=null;cart.clear();pendingSubmission=null;products=[];orders=[];orderRequest++;historyRequest++;
 document.querySelectorAll('dialog[open]').forEach(d=>d.close());$('app-root').hidden=true;$('login-view').hidden=false;$('login-error').textContent=message;
 if($('password').type==='text')$('toggle-password').click();$('password').value='';
}
async function enterApp(user){
 authEpoch++;currentUser=user;
 try{csrfToken=(await api('/auth/csrf')).token;}catch(e){showLogin(e.message);return;}
 let storage;
 try{storage=window.localStorage;}catch{/* Draft reads can fall back to an empty cart. */}
 draftStorage=createDraftStorage(storage,user.id);
 const draft=draftStorage.loadDraft();pendingSubmission=draftStorage.loadPending();cart=new Map((pendingSubmission?.body.items||draft.items).map(i=>[i.productId,i.quantity]));$('customer').value=pendingSubmission?.body.customerName||draft.customerName;customerId=pendingSubmission?.body.customerId||draft.customerId||'';
 $('login-view').hidden=true;$('app-root').hidden=false;$('staff-label').textContent=user.username;$('staff-role').textContent=roleNames[user.role];document.querySelector('.account-actions').dataset.staff=user.username+' · '+roleNames[user.role];$('avatar').textContent=user.username.slice(0,2).toUpperCase();$('password').value='';$('notice').hidden=true;
 $('cart-panel').hidden=!canSell();$('products-view').classList.toggle('without-cart',!canSell());$('new-product').hidden=!canCatalog();
 orderPage=1;orderQuery='';orderStatus='';orderSort='newest';orderSize=10;productPage=1;
 $('order-filters').reset();$('sync-warning').hidden=true;board.clear();inbox.reset(user.id);
 $('connection').className='connecting';$('connection').textContent='Đang kết nối';
 $('product-level').value='';$('product-sort').value='sku';workspace.start();renderCart();
 if(pendingSubmission&&canSell()){
  switchView('create');
  notice('Đơn chưa có kết quả. Chọn “Thử lại yêu cầu đã gửi” trong phiếu đặt hàng để kiểm tra an toàn.',true);
 }
 await refresh();
}
function button(text,cls,action,label){const b=node('button',cls,text);b.type='button';if(label)b.setAttribute('aria-label',label);b.onclick=action;return b;}
function renderProducts(){

 const filtered=filterProducts(products,{
  query:$('search').value,level:$('product-level').value,sort:$('product-sort').value,
  low:workspace.low(),high:workspace.high(),category:workspace.category
 });
 productPage=Math.min(productPage,Math.max(1,Math.ceil(filtered.length/10)));const rows=filtered.slice((productPage-1)*10,productPage*10);$('product-count').textContent=`${filtered.length} sản phẩm trong danh mục`;$('product-page-label').textContent=`Trang ${productPage} / ${Math.max(1,Math.ceil(filtered.length/10))}`;$('products-prev').disabled=productPage<=1;$('products-next').disabled=productPage*10>=filtered.length;
 $('product-rows').replaceChildren();
 for(const p of rows){const tr=node('tr');const name=node('td');name.append(workspace.thumbnail(p));const text=node('div','',p.name);text.append(node('small','',[p.sku,workspace.category(p),p.unit].filter(Boolean).join(' · ')));name.append(text);const stock=node('td');stock.append(node('span','badge '+(!p.isActive||p.stock===0?'out':p.stock<=workspace.low()?'low':p.stock>=workspace.high()?'high':''),!p.isActive?'Ngừng kinh doanh':p.stock===0?'Hết hàng':`${p.stock} có sẵn`));const actions=node('td');if(canCatalog())actions.append(button('Sửa','text-button',()=>openEdit(p),`Sửa ${p.name}`));if(canStock())actions.append(button('Điều chỉnh','text-button',()=>openStock(p),`Điều chỉnh ${p.name}`));actions.append(button('Lịch sử','text-button',()=>openHistory(p),`Lịch sử tồn kho ${p.name}`));const add=button('+','row-action',()=>{if(submitting)return;if(cart.size>=50&&!cart.has(p.id)){notice('Mỗi đơn tối đa 50 sản phẩm khác nhau.',true);return;}cart.set(p.id,Math.min(1000,(cart.get(p.id)||0)+1));saveDraft();renderCart();},`Thêm ${p.name} vào đơn`);add.disabled=!p.isActive||p.stock===0||submitting||!!pendingSubmission;if(workspace.view()==='create'&&canSell())actions.replaceChildren(add);tr.append(name,node('td','',money(p.priceVnd)),stock,actions);$('product-rows').append(tr);}
 if(!rows.length){const tr=node('tr');const td=node('td','empty','Chưa có sản phẩm phù hợp.');td.colSpan=4;tr.append(td);$('product-rows').append(tr);}
}
function renderCart(){
 if($('cart-items').contains(document.activeElement)&&document.activeElement.matches('input')&&!submitting)return;
 $('cart-items').replaceChildren();let total=0,count=0;
 for(const[id,quantity]of cart){const p=products.find(p=>p.id===id);const row=node('div','cart-item');const text=node('div','',p?.name||id);text.append(node('small','',p?money(p.priceVnd):'Sản phẩm chưa tải'));const qty=node('input');qty.type='number';qty.required=true;qty.step='1';qty.min='1';qty.max='1000';qty.value=quantity;qty.disabled=submitting||!!pendingSubmission;qty.setAttribute('aria-label',`Số lượng ${p?.name||id}`);qty.oninput=()=>{const value=Number(qty.value);if(!Number.isInteger(value)||value<1||value>1000)return;cart.set(id,value);saveDraft();$('cart-count').textContent=[...cart.values()].reduce((a,b)=>a+b,0);$('cart-total').textContent=money([...cart].reduce((sum,[key,n])=>sum+(products.find(p=>p.id===key)?.priceVnd||0)*n,0));};qty.onchange=()=>{const value=Number(qty.value);if(!Number.isInteger(value)||value<1||value>1000)qty.value=cart.get(id);};const remove=button('×','',()=>{cart.delete(id);saveDraft();renderCart();},`Xóa ${p?.name||id}`);remove.disabled=submitting||!!pendingSubmission;row.append(text,qty,remove);$('cart-items').append(row);count+=quantity;total+=(p?.priceVnd||0)*quantity;}
 if(!cart.size){const empty=node('div','empty');empty.append(node('strong','','Chưa có sản phẩm'),'Chọn dấu + ở danh mục để bắt đầu.');$('cart-items').append(empty);}
 $('cart-count').textContent=count;$('cart-total').textContent=money(total);$('submit-order').disabled=submitting||(!cart.size&&!pendingSubmission);$('submit-order').textContent=submitting?'Đang xác nhận…':pendingSubmission?'Thử lại yêu cầu đã gửi':'Kiểm tra đơn hàng';$('customer-select').disabled=$('customer').disabled=submitting||!!pendingSubmission;
}
function renderOrders(){
 $('order-count').textContent=orderTotalAll;$('order-results').textContent=`${orderTotal} đơn phù hợp / ${orderTotalAll} đơn trong hệ thống`;$('orders-page').textContent=`Trang ${orderPage} / ${Math.max(1,Math.ceil(orderTotal/orderSize))}`;$('order-rows').replaceChildren();
 for(const o of orders){const tr=node('tr');const id=node('td');const block=node('div');block.append(button('#'+o.id.slice(0,8).toUpperCase(),'text-button',()=>showOrder(o.id)));block.append(node('small','',new Date(o.createdAt).toLocaleString('vi-VN')));id.append(block);const status=node('td');status.append(node('span','badge '+o.status,labels[o.status]||o.status));tr.append(id,node('td','',o.customerName),status,node('td','',o.status==='Accepted'?money(o.totalVnd):'—'),node('td','',o.reason));$('order-rows').append(tr);}
 if(!orders.length){const tr=node('tr');const td=node('td','empty','Không có đơn phù hợp. Thử thay đổi bộ lọc hoặc tạo đơn từ danh mục sản phẩm.');td.colSpan=5;tr.append(td);$('order-rows').append(tr);}
}
function orderPaging(busy=false){$('orders-prev').disabled=busy||orderPage<=1;$('orders-next').disabled=busy||orderPage*orderSize>=orderTotal;}
async function loadOrders(){
 const request=++orderRequest;orderPaging(true);
 const query=new URLSearchParams({q:orderQuery,status:orderStatus,page:String(orderPage),pageSize:String(orderSize),sort:orderSort});
 try{const result=await api('/orders/search?'+query);if(request!==orderRequest)return;orders=result.items;orderTotal=result.total;orderTotalAll=result.totalAll;const last=Math.max(1,Math.ceil(orderTotal/orderSize));if(orderPage>last){orderPage=last;return await loadOrders();}renderOrders();}
 finally{if(request===orderRequest)orderPaging();}
}
async function applyOrderFilters(){orderPage=1;orderQuery=$('order-query').value.trim();orderStatus=$('order-status').value;orderSize=Number($('order-size').value);orderSort=$('order-sort').value;
 const submit=$('order-filters').querySelector('.primary');setBusy(submit,true);
 try{await loadOrders();}catch(error){notice(error.message,true);}finally{setBusy(submit,false);}}
let refreshQueued=false;
async function refresh(quiet=false){
 if(!currentUser)return;
 if(refreshing){if(!quiet)refreshQueued=true;return;}
 const epoch=authEpoch;refreshing=true;
 $('retry-sync').disabled=true;
 if(!quiet)for(const id of ['refresh-dashboard','refresh','refresh-orders'])setBusy($(id),true);
 try{
  const result=await Promise.allSettled([api('/products'),loadOrders(),api('/dashboard')]);if(epoch!==authEpoch)return;
  const oldLow=workspace.low(),oldHigh=workspace.high();
  if(result[2].status==='fulfilled'){
   const data=result[2].value;
   if(data.inventory?.settings)workspace.setSettings(data.inventory.settings);
   board.render(data,result[0].value);
  }
  if(result[0].status==='fulfilled'){
   const changed=JSON.stringify(products)!==JSON.stringify(result[0].value);
   products=result[0].value;
   if(!quiet||changed||oldLow!==workspace.low()||oldHigh!==workspace.high()){renderProducts();renderCart();}
   if(result[2].value?.inventory)workspace.synced(products);
  }
  const failed=result.find(r=>r.status==='rejected');const inventoryDown=result[0].status==='rejected'||(result[2].status==='fulfilled'&&result[2].value?.inventoryAvailable===false);
  const wasOffline=!$('sync-warning').hidden,offline=!!failed||inventoryDown;
  inbox.update(result[0].value,result[2].value);
  $('sync-warning').hidden=!offline;
  $('sync-message').textContent=result[1].status==='rejected'?
   'Chưa tải được đơn hàng. Dữ liệu hiển thị có thể cũ. Giỏ nháp được giữ lại.':
   inventoryDown?'Kho tạm mất kết nối. Số lượng hiển thị có thể cũ. Bạn vẫn có thể tra cứu đơn hàng.':
   'Chưa cập nhật được đầy đủ thống kê.';
  $('connection').className=offline?'offline':'';
  $('connection').textContent=offline?'Gián đoạn':'Đã kết nối';
  if(wasOffline&&!offline){
   workspace.recovered();
   if($('notice').hidden)notice('Đã kết nối lại và cập nhật dữ liệu.');
  }
 }finally{
  refreshing=false;
  $('retry-sync').disabled=false;
  for(const id of ['refresh-dashboard','refresh','refresh-orders'])setBusy($(id),false);
  if(refreshQueued){refreshQueued=false;refresh();}
 }
}
$('retry-sync').onclick=()=>refresh();
window.addEventListener('online',()=>refresh());
function historyPaging(busy=false){$('history-prev').disabled=busy||historyPage<=1;$('history-next').disabled=busy||historyPage*5>=historyTotal;}
async function openHistory(product){historyProduct=product;historyPage=1;historyTotal=0;historyKind='movements';$('history-kind').value=historyKind;$('history-product').textContent=product.name+' · '+product.sku;if(!$('history-dialog').open)$('history-dialog').showModal();await loadHistory();}
async function loadHistory(){
 const request=++historyRequest;historyPaging(true);$('history-rows').replaceChildren();$('history-page').textContent='';$('history-message').textContent='Đang tải lịch sử…';
 try{const result=await api(`/products/${historyProduct.id}/${historyKind}?page=${historyPage}&pageSize=5`);if(request!==historyRequest)return;historyTotal=result.total;$('history-message').textContent=`${historyTotal} bản ghi · ${historyKind==='movements'?'Nhập / trừ kho':'Tạo / sửa sản phẩm'}`;$('history-page').textContent=`Trang ${historyPage} / ${Math.max(1,Math.ceil(historyTotal/5))}`;
 for(const m of result.items){
  const row=node('tr'),change=node('td'),order=node('td');let description=m.reason;
  if(historyKind==='movements'){
   change.append(node('span','badge '+(m.delta<0?'out':''),(m.delta>0?'+':'')+m.delta));
   description=m.reason==='Initial stock'?'Tồn ban đầu':m.reason==='Order accepted'?'Trừ kho khi chấp nhận đơn':m.reason;
   if(m.orderId)order.append(button('#'+m.orderId.slice(0,8).toUpperCase(),'text-button',()=>{$('history-dialog').close();showOrder(m.orderId);}));else order.textContent='—';
  }else{
   change.textContent={Created:'Tạo sản phẩm',Updated:'Sửa thông tin',StockAdjusted:'Điều chỉnh kho'}[m.action]||m.action;order.textContent='—';
   const before=m.before,after=m.after,changes=[];
   if(before){if(before.name!==after.name)changes.push(`Tên: ${before.name} → ${after.name}`);if(before.priceVnd!==after.priceVnd)changes.push(`Giá: ${money(before.priceVnd)} → ${money(after.priceVnd)}`);if(before.isActive!==after.isActive)changes.push(after.isActive?'Mở bán lại':'Ngừng bán');if(before.stock!==after.stock)changes.push(`Tồn: ${before.stock} → ${after.stock}`);}
   else changes.push(`${after.name} · ${money(after.priceVnd)} · Tồn ${after.stock}`);
   description=[m.reason,...changes].join(' · ');
  }
  row.append(node('td','',new Date(m.createdAt).toLocaleString('vi-VN')),change,node('td','',description),node('td','',m.actorName||'Không ghi nhận (dữ liệu cũ)'),order);Array.from(row.cells).forEach((td,i)=>td.dataset.label=['Thời gian','Thay đổi','Nội dung','Nhân viên','Đơn hàng'][i]);$('history-rows').append(row);
 }
 if(!result.items.length)$('history-message').textContent='Chưa có bản ghi cho loại lịch sử này. Dữ liệu cũ không được bổ sung người thao tác giả định.';
 }catch(error){if(request===historyRequest)$('history-message').textContent=error.message;}finally{if(request===historyRequest)historyPaging();}
}
function switchView(view){workspace.navigate(view);}
function openStock(p){adjusting=p;$('stock-form').reset();$('stock-form').querySelector('.form-error').textContent='';$('stock-product').textContent=`${p.name} · ${p.sku} · Hiện có ${p.stock}`;$('stock-dialog').showModal();}
async function showOrder(id,quiet=false){
 const epoch=authEpoch;focusedOrder=id;
 try{
 const [o,events]=await Promise.all([api('/orders/'+id),api('/orders/'+id+'/events')]);if(epoch!==authEpoch||focusedOrder!==id)return;
 $('order-detail').dataset.pending=String(['Pending','Cancelling'].includes(o.status));$('order-detail').replaceChildren();
 for(const[k,v]of [['Mã đơn',o.id],['Khách hàng',o.customerName],['Người tạo',o.createdByName||'Không ghi nhận (dữ liệu cũ)'],['Trạng thái',labels[o.status]],['Ghi chú',o.reason],['Lần xử lý',o.attempts],['Cập nhật',new Date(o.updatedAt).toLocaleString('vi-VN')]]){const line=node('div','detail-line');line.append(node('span','',k),node('strong','',v));$('order-detail').append(line);}
 if(['Pending','Cancelling'].includes(o.status))$('order-detail').append(node('p','sync-warning',o.nextAttemptAt<0?'Đơn đã lưu. Quản trị viên cần kiểm tra mục Đơn cần xử lý.':'Đơn đã được lưu. Hệ thống tự thử lại, trạng thái tại đây tự cập nhật. Không tạo lại đơn mới.'));
 for(const item of o.requestedItems){const product=o.lines.find(p=>p.productId===item.productId)||products.find(p=>p.id===item.productId);const line=node('div','detail-line');line.append(node('span','',product?.name||item.productId),node('span','',`× ${item.quantity}`));$('order-detail').append(line);}
 if(o.status==='Accepted'){const line=node('div','detail-line');line.append(node('strong','','Tổng tiền'),node('strong','',money(o.totalVnd)));$('order-detail').append(line);}
 $('order-detail').append(node('h3','','Lịch sử xử lý'));
 if(!events.length)$('order-detail').append(node('p','muted','Đơn cũ chưa có lịch sử xử lý.'));
 for(const event of events)$('order-detail').append(node('p','timeline-entry',`${new Date(event.createdAt).toLocaleString('vi-VN')} · ${labels[event.status]} · ${event.actorName||'Không ghi nhận'} — ${event.reason}`));
 const actions=node('div','actions receipt-actions');
 actions.append(workspace.printOrder(o));
 if(o.priceChanged&&canSell()&&!pendingSubmission&&!cart.size&&!submitting){
  actions.append(button('Xem lại giá trong giỏ','primary',()=>{
   if(cart.size||pendingSubmission||submitting)return;
   cart=new Map(o.requestedItems.map(i=>[i.productId,i.quantity]));
   customerId=o.customerId;$('customer').value=o.customerName;
   saveDraft();$('order-dialog').close();switchView('create');refresh();
  }));
 }
 if(o.status==='Accepted'&&canSell())actions.append(button('Hủy đơn và hoàn kho','secondary danger',()=>workspace.cancel(o)));
 $('order-detail').append(actions);
 if(!quiet&&!$('order-dialog').open)$('order-dialog').showModal();
 }catch(error){if(epoch===authEpoch&&!quiet)notice(error.message,true);}
}
function openEdit(product){editing=product;$('edit-form').reset();$('edit-sku').textContent='SKU: '+product.sku;$('edit-name').value=product.name;$('edit-price').value=product.priceVnd;$('edit-active').checked=product.isActive;$('edit-form').querySelector('.form-error').textContent='';workspace.metadata('edit',product);$('edit-dialog').showModal();}
$('submit-order').onclick=()=>{
 if(submitting||!canSell())return;if(pendingSubmission){sendOrder();return;}
 const invalid=[...$('cart-items').querySelectorAll('input')].find(input=>!input.checkValidity());if(invalid){invalid.reportValidity();return;}
 const customerName=$('customer').value.trim();if(customerName.length<2){notice('Tên khách hàng cần ít nhất 2 ký tự.',true);$('customer').focus();return;}if(!cart.size)return;
 for(const [id] of cart){const p=products.find(p=>p.id===id);if(!p||!p.isActive){notice('Giỏ có sản phẩm ngừng kinh doanh hoặc không còn tồn tại. Hãy xóa sản phẩm đó.',true);return;}}
 confirmation={customerName,...(customerId?{customerId}:{}),items:[...cart].map(([productId,quantity])=>({productId,quantity,expectedPriceVnd:products.find(p=>p.id===productId).priceVnd}))};$('confirm-detail').replaceChildren();
 const customer=node('p','', 'Khách hàng: '+customerName);$('confirm-detail').append(customer);let total=0;
 for(const item of confirmation.items){const product=products.find(p=>p.id===item.productId);const line=node('div','detail-line');line.append(node('span','',product.name+' × '+item.quantity),node('strong','',money(product.priceVnd*item.quantity)));$('confirm-detail').append(line);total+=product.priceVnd*item.quantity;}
 $('confirm-detail').append(node('p','', 'Tạm tính: '+money(total)));$('confirm-error').textContent='';$('confirm-dialog').showModal();
};
$('confirm-submit').onclick=async()=>{
 if(submitting||!confirmation)return;
 const candidate={key:crypto.randomUUID(),body:confirmation};
 try{draftStorage.savePending(candidate);}catch{$('confirm-error').textContent='Không lưu được yêu cầu an toàn. Kiểm tra quyền lưu trữ trước khi gửi.';return;}
 pendingSubmission=candidate;confirmation=null;$('confirm-dialog').close();await sendOrder();
};
async function sendOrder(){
 if(submitting||!pendingSubmission)return;submitting=true;const epoch=authEpoch;const request=pendingSubmission;renderCart();renderProducts();
 let order;
 try{
  const result=await api('/orders',{method:'POST',headers:{'Idempotency-Key':request.key},body:JSON.stringify(request.body)});
  if(!result.id||!labels[result.status])throw new Error('Chưa xác định được trạng thái đơn.');
  order=result;
 }catch(error){
  if(epoch!==authEpoch)return;
  if([400,403,409,413].includes(error.status)){
   pendingSubmission=null;
   try{draftStorage.clearPending();}catch{/* A denied request cannot create an order. */}
   notice(error.message,true);
  }else notice(error.message+' Yêu cầu được giữ nguyên. Bấm thử lại để tránh tạo trùng.',true);
  return;
 }finally{
  submitting=false;
  if(currentUser&&!order){renderCart();renderProducts();}
 }
 if(epoch!==authEpoch)return;
 pendingSubmission=null;
 if(order.priceChanged){
  try{draftStorage.clearPending();}catch{/* Safe to replay this rejected request. */}
  saveDraft();renderCart();renderProducts();
  notice(order.reason+' Giỏ hàng được giữ lại. Hãy kiểm tra giá mới trước khi gửi đơn khác.',true);
  await refresh();
  return;
 }
 cart.clear();customerId='';$('customer').value=$('customer-select').value='';
 try{draftStorage.clearPending();}catch{/* Replaying a saved key returns the same order. */}
 saveDraft();orderPage=1;orderQuery='';orderStatus='';orderSort='newest';
 $('order-sort').value='newest';$('order-query').value='';$('order-status').value='';
 const code='#'+order.id.slice(0,8).toUpperCase();
 notice(order.status==='Pending'?'Đã lưu đơn '+code+'. Hệ thống đang xác nhận tồn kho.':labels[order.status]+' · '+code+'. '+order.reason,order.status==='Rejected');
 renderCart();renderProducts();switchView('orders');await refresh();
}
$('edit-form').onsubmit=async event=>{event.preventDefault();const form=event.currentTarget;const submit=form.querySelector('button.primary');setBusy(submit,true);try{
 await api('/products/'+editing.id,{method:'PATCH',body:JSON.stringify({name:$('edit-name').value,priceVnd:Number($('edit-price').value),isActive:$('edit-active').checked,version:editing.version,...await workspace.readMetadata('edit')})});$('edit-dialog').close();notice('Đã cập nhật sản phẩm.');await refresh();
 }catch(error){form.querySelector('.form-error').textContent=error.message;}finally{setBusy(submit,false);}};
$('new-product').onclick=()=>{$('product-form').reset();$('product-form').querySelector('.form-error').textContent='';workspace.metadata('product');$('product-dialog').showModal();};
$('product-form').onsubmit=async event=>{event.preventDefault();const form=event.currentTarget;const submit=form.querySelector('button.primary');setBusy(submit,true);const values=Object.fromEntries(new FormData(form));try{await api('/products',{method:'POST',body:JSON.stringify({...values,...await workspace.readMetadata('product'),priceVnd:Number(values.priceVnd),initialStock:Number(values.initialStock)})});$('product-dialog').close();notice('Đã thêm sản phẩm.');await refresh();}catch(error){form.querySelector('.form-error').textContent=error.message;}finally{setBusy(submit,false);}};
$('stock-form').onsubmit=async event=>{event.preventDefault();const form=event.currentTarget;const submit=form.querySelector('button.primary');const values=Object.fromEntries(new FormData(form));if(Number(values.delta)===0){form.querySelector('.form-error').textContent='Số lượng thay đổi phải khác 0.';return;}setBusy(submit,true);try{await api(`/products/${adjusting.id}/stock`,{method:'PATCH',body:JSON.stringify({delta:Number(values.delta),version:adjusting.version,reason:values.reason})});$('stock-dialog').close();notice('Đã cập nhật tồn kho.');await refresh();}catch(error){form.querySelector('.form-error').textContent=error.message+' Đóng biểu mẫu và kiểm tra lịch sử trước khi nhập lại; phiên bản cũ được giữ để tránh cộng/trừ lặp.';await refresh(true);}finally{setBusy(submit,false);}};
document.querySelectorAll('[data-close]').forEach(b=>b.onclick=()=>b.closest('dialog').close());$('search').oninput=$('product-sort').onchange=$('product-level').onchange=()=>{productPage=1;renderProducts();};$('refresh').onclick=()=>refresh();$('refresh-orders').onclick=()=>refresh();
$('customer').oninput=()=>{customerId='';$('customer-select').value='';saveDraft();};
$('products-prev').onclick=()=>{productPage--;renderProducts();};$('products-next').onclick=()=>{productPage++;renderProducts();};
$('login-form').onsubmit=async event=>{event.preventDefault();setBusy($('login-submit'),true);$('login-error').textContent='';try{csrfToken=(await api('/auth/csrf')).token;const user=await api('/auth/login',{method:'POST',body:JSON.stringify({username:$('username').value,password:$('password').value})});await enterApp(user);}catch(error){$('login-error').textContent=error.message;}finally{setBusy($('login-submit'),false);}};
let changingPassword=false;
$('change-password').onclick=()=>{
 if(submitting)return;
 $('password-form').reset();$('password-form').querySelector('.form-error').textContent='';$('password-dialog').showModal();
};
$('password-dialog').addEventListener('close',()=>{$('password-form').reset();});
$('password-form').onsubmit=async event=>{
 event.preventDefault();if(changingPassword)return;
 const form=event.currentTarget,submit=form.querySelector('button.primary'),error=form.querySelector('.form-error');
 const currentPassword=$('current-password').value,newPassword=$('new-password').value;
 error.textContent='';
 if(newPassword!==$('confirm-password').value){error.textContent='Hai lần nhập mật khẩu mới chưa khớp.';return;}
 if(!newPassword.trim()||newPassword===currentPassword){error.textContent='Mật khẩu mới phải khác mật khẩu hiện tại và không chỉ gồm khoảng trắng.';return;}
 changingPassword=true;setBusy(submit,true);
 try{
  await api('/auth/password',{method:'POST',body:JSON.stringify({currentPassword,newPassword})});
  showLogin('Đã đổi mật khẩu và đăng xuất mọi phiên. Đăng nhập lại bằng mật khẩu mới.');
 }catch(failure){
  error.textContent=failure.status?failure.message:'Chưa xác nhận được kết quả. Đăng nhập lại bằng mật khẩu mới để kiểm tra trước khi thử đổi lại.';
 }finally{changingPassword=false;setBusy(submit,false);$('current-password').value='';$('new-password').value='';$('confirm-password').value='';}
};
$('logout').onclick=async()=>{if(submitting)return;try{await api('/auth/logout',{method:'POST',body:'{}'});showLogin();}catch(error){notice(error.message,true);}};
async function start(){try{const user=await api('/auth/me');await enterApp(user);}catch(error){showLogin(error.status===401?'':error.message);}}
start();setInterval(()=>{if(currentUser&&$('order-dialog').open&&focusedOrder&&$('order-detail').dataset.pending==='true'){showOrder(focusedOrder,true);return;}if(currentUser&&!document.hidden&&!submitting&&!document.querySelector('dialog[open]')&&!document.activeElement.matches('input,select'))refresh(true);},5000);

$('order-filters').onsubmit=event=>{event.preventDefault();applyOrderFilters();};
$('clear-filters').onclick=()=>{$('order-filters').reset();applyOrderFilters();};
$('orders-prev').onclick=async()=>{orderPage=Math.max(1,orderPage-1);try{await loadOrders();}catch(error){notice(error.message,true);}};
$('orders-next').onclick=async()=>{orderPage++;try{await loadOrders();}catch(error){notice(error.message,true);}};
$('history-prev').onclick=()=>{historyPage=Math.max(1,historyPage-1);loadHistory();};
$('history-next').onclick=()=>{historyPage++;loadHistory();};

$('refresh-dashboard').onclick=()=>{refresh();workspace.overview();};
$('history-kind').onchange=()=>{historyKind=$('history-kind').value;historyPage=1;loadHistory();};
