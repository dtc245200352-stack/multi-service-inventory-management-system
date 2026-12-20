const count=n=>n.toLocaleString('vi-VN');
const cash=n=>count(n)+' ₫';
const timestamp=ms=>new Date(ms).toLocaleString('vi-VN');
const quantity=rows=>rows.reduce((total,row)=>total+row.qty,0);

export function orderReceipt(order,catalog,status){
 const accepted=order.status==='Accepted';
 const lines=order.requestedItems.map(item=>{
  const saved=order.lines.find(x=>x.productId===item.productId);
  const product=saved||catalog.find(x=>x.id===item.productId);
  return {sku:product?.sku||'—',name:product?.name||item.productId,qty:item.quantity,price:saved?.priceVnd};
 });
 return {
  title:'Đơn hàng',id:order.id,time:order.createdAt,
  fields:[['Khách hàng',order.customerName],['Người lập',order.createdByName],['Trạng thái',status],['Ghi chú',order.reason]],
  headers:['SKU','Sản phẩm','Số lượng',...(accepted?['Đơn giá','Thành tiền']:[])],
  rows:lines.map(x=>[x.sku,x.name,count(x.qty),...(accepted?[x.price==null?'—':cash(x.price),x.price==null?'—':cash(x.price*x.qty)]:[])]),
  totals:[['Tổng số lượng',count(quantity(lines))],...(accepted?[['Tổng tiền',cash(order.totalVnd)]]:[])],
  signers:['Người lập đơn','Khách hàng']
 };
}

export function stockReceipt(lines){
 const first=lines[0],priced=first.kind==='in',incoming=priced||first.kind==='return';
 const titles={in:'Phiếu nhập kho',out:'Phiếu xuất kho',count:'Phiếu kiểm kê',sale:'Phiếu xuất theo đơn',return:'Phiếu hoàn hàng'};
 const audit=first.kind==='count';
 return {
  title:titles[first.kind],id:first.orderId||first.documentId,time:first.createdAt,
  fields:[[first.orderId?'Mã đơn liên kết':'Nhà cung cấp',first.orderId||first.supplier],['Người ghi',first.actor],
   ['Nội dung',first.kind==='sale'?'Xuất hàng theo đơn':first.reason]],
  headers:['SKU','Sản phẩm',...(audit?['Tồn sổ','Thực tế','Chênh lệch']:['Số lượng']),...(priced?['Giá nhập','Thành tiền']:[])],
  rows:lines.map(x=>[x.sku,x.name,...(audit?[count(x.before),count(x.after),count(x.delta)]:[count(Math.abs(x.delta))]),
   ...(priced?[cash(x.unitCost),cash(x.unitCost*x.delta)]:[])]),
  totals:[[audit?'Chênh lệch ròng':'Tổng số lượng',count(lines.reduce((n,x)=>n+(audit?x.delta:Math.abs(x.delta)),0))],
   ...(priced?[['Tổng tiền nhập',cash(lines.reduce((n,x)=>n+x.unitCost*x.delta,0))]]:[])],
  signers:[incoming?'Người giao hàng':audit?'Người kiểm kê':'Người nhận hàng','Thủ kho']
 };
}

// One isolated, printable article; never render customer input as HTML.
export function printReceipt(store,doc){
 const make=(tag,value)=>{
  const el=document.createElement(tag);
  if(value!=null)el.textContent=value;
  return el;
 };
 const article=make('article');article.id='print-receipt';
 const head=make('header');
 head.append(make('strong',store),make('span',timestamp(doc.time)));
 article.append(head,make('h1',doc.title),make('p',doc.id));
 const fields=make('dl');
 for(const [label,v] of doc.fields)if(v)fields.append(make('dt',label),make('dd',v));
 article.append(fields);
 const table=make('table'),titles=table.createTHead().insertRow(),body=table.createTBody();
 for(const label of doc.headers)titles.append(make('th',label));
 for(const row of doc.rows){
  const tr=body.insertRow();
  for(const cell of row)tr.append(make('td',cell));
 }
 const totals=make('section');
 for(const [label,value] of doc.totals){
  const line=make('div');line.append(make('span',label),make('strong',value));totals.append(line);
 }
 const signatures=make('div');signatures.className='signatures';
 for(const text of doc.signers)signatures.append(make('b',text));
 totals.append(signatures);
 article.append(table,totals);
 document.getElementById('print-receipt')?.remove();
 document.body.append(article);
 window.addEventListener('afterprint',()=>article.remove(),{once:true});
 window.print();
}
