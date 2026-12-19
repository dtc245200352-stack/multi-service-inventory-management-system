import {icon, filterProducts} from './interface.mjs';

const format=value=>value.toLocaleString('vi-VN');
function element(tag,cls,text){
 const el=document.createElement(tag);el.className=cls;
 if(text!==undefined)el.textContent=text;
 return el;
}
function svgElement(tag,attributes){
 const el=document.createElementNS('http://www.w3.org/2000/svg',tag);
 for(const [key,value] of Object.entries(attributes))el.setAttribute(key,value);
 return el;
}
export function dashboard({$,labels,openHistory,orderFilter}){
 let catalog=null,inventory=null,lastCounts='',lastPlot='';
 const chart=$('stock-plot');
 function stockPlot(){
  if(!catalog||!inventory){
   lastPlot='';chart.replaceChildren(element('p','empty','Chưa nhận được dữ liệu kho.'));return;
  }
  const {low,high}=inventory.settings;
  const limit=chart.clientWidth<350?5:chart.clientWidth<490?6:8;
  const rows=filterProducts(catalog.filter(x=>x.isActive),{sort:$('stock-chart-sort').value,query:'',low,high}).slice(0,limit);
  const snapshot=JSON.stringify([rows,low,high]);
  if(snapshot===lastPlot)return;
  lastPlot=snapshot;
  if(!rows.length){chart.replaceChildren(element('p','empty','Chưa có sản phẩm đang bán.'));return;}
  const max=Math.max(4,...rows.map(x=>x.stock));
  const step=10**Math.max(0,Math.floor(Math.log10(max))-1);
  const ceiling=Math.ceil(max/(4*step))*4*step;
  const compact=new Intl.NumberFormat('vi-VN',{notation:'compact',maximumFractionDigits:1});
  const tick=value=>value>9999?compact.format(value):format(value);
  const axis=element('div','axis'),plot=element('div','columns');
  for(let i=4;i>=0;i--)axis.append(element('span','',tick(ceiling*i/4)));
  for(const p of rows){
   const name=p.name+' · '+p.sku+' · '+format(p.stock)+' '+p.unit;
   const col=element('button','column '+(!p.stock?'out':p.stock<=low?'low':p.stock>=high?'high':''));
   col.title=name;col.setAttribute('aria-label','Xem lịch sử '+name);col.onclick=()=>openHistory(p);
   const bar=svgElement('svg',{'aria-hidden':'true',width:'100%',height:'100%'});
   const height=p.stock*100/ceiling;
   bar.append(svgElement('rect',{width:'100%',height:height+'%',y:(100-height)+'%',rx:'5'}));
   const tag=element('span','bar-value',tick(p.stock));
   const spacer=svgElement('svg',{'aria-hidden':'true',width:1,height:height+'%'});
   col.append(bar,tag,spacer,element('span','bar-label',p.sku));plot.append(col);
  }
  chart.replaceChildren(axis,plot);
 }
 $('stock-chart-sort').onchange=stockPlot;
 let previousWidth=0;
 new ResizeObserver(([entry])=>{
  if(entry.contentRect.width&&entry.contentRect.width!==previousWidth){previousWidth=entry.contentRect.width;stockPlot();}
 }).observe(chart);
 function orderPlot(o){
  const keys=['Accepted','Pending','Rejected','Cancelling','Cancelled'];
  const values=keys.map(k=>o[k.toLowerCase()]);
  if(lastCounts===values.join('-'))return;
  lastCounts=values.join('-');
  const ring=element('div','ring'),legend=element('div','ring-legend');
  const svg=svgElement('svg',{viewBox:'0 0 120 120','aria-hidden':'true'});
  const attrs={cx:60,cy:60,r:51,fill:'none','stroke-width':15,pathLength:100};
  svg.append(svgElement('circle',{...attrs,stroke:'#e9eef3'}));
  let offset=0;
  const gap=values.filter(Boolean).length>1?0.8:0;
  keys.forEach((k,i)=>{
   const n=values[i],fraction=o.total?100*n/o.total:0;
   if(n){
    const size=fraction-Math.min(gap,fraction/3);
    svg.append(svgElement('circle',{...attrs,class:k,'stroke-dasharray':size+' '+(100-size),'stroke-dashoffset':-offset}));
    offset+=fraction;
   }
   const link=element('button','legend-item '+k);
   link.append(element('span','dot'),labels[k],element('strong','',format(n)));
   link.onclick=()=>orderFilter(k);legend.append(link);
  });
  ring.append(svg,element('strong','',format(o.total)),element('small','','Đơn hàng'));
  $('order-ring').replaceChildren(ring,legend);
 }
 function render(data,items){
  const o=data.orders;
  inventory=data.inventory;catalog=items;
  const i=inventory;
  orderPlot(o);stockPlot();
  $('dash-total').textContent=format(o.total);
  $('order-summary').textContent=format(o.accepted)+' đã chấp nhận';
  $('pending-age').hidden=!o.pending;
  if(o.pending)$('pending-age').textContent='Đơn chờ lâu nhất từ '+new Date(o.oldestPendingAt).toLocaleString('vi-VN')+'. Hệ thống tự thử lại.';
  $('stat-products').textContent=i?format(i.products):'—';
  $('active-products').textContent=i?format(i.activeProducts)+' đang bán':'Chưa đồng bộ';
  $('stat-stock').textContent=i?format(i.stockUnits):'—';
  $('stat-restock').textContent=i?format(i.lowStock+i.outOfStock):'—';
  $('stock-summary').textContent=i?i.lowStock+' sắp hết · '+i.outOfStock+' đã hết':'Chưa đồng bộ';
  const alerts=i?i.lowStock+i.outOfStock+(items||[]).filter(p=>p.isActive&&p.stock>=i.settings.high).length:0;
  for(const id of ['alert-count','nav-alerts'])if($(id)){$(id).hidden=!alerts;$(id).textContent=alerts;}
  const time=ms=>new Date(ms).toLocaleTimeString('vi-VN');
  $('dashboard-time').textContent='Đơn hàng cập nhật lúc '+time(o.generatedAt)+(i?' · Kho cập nhật lúc '+time(i.generatedAt):' · Kho đang mất kết nối');
  const list=$('attention-list');list.replaceChildren();
  if(!i||!i.attention.length)list.append(element('p','empty',i?'Tất cả sản phẩm đang bán đều trên ngưỡng sắp hết.':'Chưa nhận được dữ liệu kho.'));
  else for(const p of i.attention.slice(0,5)){
   const row=element('button','attention-row'),name=element('span','',p.name);
   const thumb=element('span','mini-product');thumb.append(icon('products'));name.append(element('small','',p.sku));
   row.append(thumb,name,element('span','badge '+(p.stock?'low':'out'),p.stock?'Còn '+format(p.stock):'Hết hàng'));
   row.onclick=()=>openHistory(p);list.append(row);
  }
 }
 function clear(){
  lastCounts=lastPlot='';inventory=catalog=null;
  for(const id of ['order-ring','attention-list','stock-plot','dashboard-time','order-summary','stock-summary','active-products'])$(id).replaceChildren();
  for(const id of ['stat-products','stat-stock','stat-restock','dash-total'])$(id).textContent='—';
  $('pending-age').hidden=$('alert-count').hidden=true;
 }
 return {render,clear};
}
