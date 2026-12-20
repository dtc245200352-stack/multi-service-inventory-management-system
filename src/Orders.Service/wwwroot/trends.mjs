// Calendar days use the browser's local timezone, just like the date inputs.
export function dayKey(d){
 return [String(d.getFullYear()).padStart(4,'0'),String(d.getMonth()+1).padStart(2,'0'),String(d.getDate()).padStart(2,'0')].join('-');
}
export function rangeFor(key,today=new Date()){
 const from=new Date(today),last=new Date(today);
 if(key==='month')from.setDate(1);
 else if(key==='previous'){
  from.setDate(1);from.setMonth(from.getMonth()-1);last.setDate(0);
 }else from.setDate(from.getDate()-Number(key)+1);
 return [dayKey(from),dayKey(last)];
}
const ordinal=d=>Date.parse(dayKey(d)+'T00:00:00Z')/86400000;
const plus=(d,n)=>{const date=new Date(d);date.setDate(date.getDate()+n);return date;};
const short=d=>dayKey(d).slice(5).split('-').reverse().join('/');
export function trendBuckets(from,until,rows,sales){
 const first=ordinal(from),days=ordinal(until)-first;
 const step=days<=31?1:days<=217?7:Math.ceil(days/31);
 const bins=Array.from({length:Math.ceil(days/step)},(_,i)=>{
  const start=plus(from,i*step),end=plus(from,Math.min(days,(i+1)*step)-1);
  return {label:short(start),period:dayKey(start)===dayKey(end)?start.toLocaleDateString('vi-VN'):
   start.toLocaleDateString('vi-VN')+' – '+end.toLocaleDateString('vi-VN'),values:[0,0]};
 });
 for(const row of rows){
  if(row.createdAt<from.getTime()||row.createdAt>=until.getTime())continue;
  const bin=bins[Math.floor((ordinal(new Date(row.createdAt))-first)/step)];
  if(sales){
   bin.values[0]++;
   if(row.status==='Accepted')bin.values[1]+=row.totalVnd;
  }else bin.values[row.delta<0?1:0]+=Math.abs(row.delta);
 }
 return {bins,step};
}

const tick=new Intl.NumberFormat('vi-VN',{notation:'compact',maximumFractionDigits:1});
const fmt=n=>n.toLocaleString('vi-VN');
export function trendChart({node,group,money},series,sales,metric,setMetric){
 const {bins,step}=series;
 const panel=group('panel chart trend');
 const heading=group('trend-heading',node('h2','',sales?'Xu hướng đơn hàng':'Biến động kho'));
 const keys=metric===-1?[0,1]:[metric];
 const labels=sales?['Số đơn','Giá trị đã chấp nhận']:['Nhập','Xuất'];
 const choice=node('select');
 choice.setAttribute('aria-label','Chỉ số biểu đồ');
 if(sales)choice.append(new Option('Số đơn','0'),new Option('Giá trị đơn (₫)','1'));
 else choice.append(new Option('Nhập và xuất','-1'),new Option('Chỉ nhập','0'),new Option('Chỉ xuất','1'));
 choice.value=String(metric);choice.onchange=()=>setMetric(Number(choice.value));
 heading.append(choice);
 const max=Math.max(...bins.flatMap(b=>keys.map(k=>b.values[k])));
 const unit=10**Math.max(0,Math.floor(Math.log10(max/4||1)));
 const ceiling=Math.max(4,Math.ceil(max/4/unit)*4*unit);
 const axis=group('trend-scale'),bars=group('trend-bars');
 for(let i=4;i>=0;i--)axis.append(node('span','',tick.format(i*ceiling/4)));
 const hint=node('p','muted trend-hint');
 const defaultHint=(step===1?'Theo ngày':'Mỗi nhóm '+step+' ngày')+' · Chọn cột để xem chi tiết';
 hint.textContent=defaultHint;
 const every=Math.max(1,Math.ceil(bins.length/6));
 bins.forEach(({label,period,values},index)=>{
  const col=node('button','trend-column');col.type='button';
  const text=period+' · '+keys.map(k=>labels[k]+' '+(sales&&k===1?money(values[k]):fmt(values[k]))).join(' · ');
  col.setAttribute('aria-label',text);
  const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
  svg.setAttribute('aria-hidden','true');
  keys.forEach((k,i)=>{
   const rect=document.createElementNS(svg.namespaceURI,'rect');
   const h=values[k]*100/ceiling;
   for(const [key,val] of Object.entries({x:keys.length===1?'12%':(i?'52%':'5%'),y:(100-h)+'%',width:keys.length===1?'76%':'43%',height:h+'%',rx:2}))
    rect.setAttribute(key,val);
   if(!sales&&k===1)rect.setAttribute('fill','#7186df');
   svg.append(rect);
  });
  col.append(svg);
  if(index%every===0)col.append(node('span',index/every%2?'sparse':'',label));
  col.onmouseenter=col.onfocus=col.onclick=()=>{hint.textContent=text;};
  col.onblur=()=>{hint.textContent=defaultHint;};
  col.onmouseleave=()=>{if(document.activeElement!==col)hint.textContent=defaultHint;};
  bars.append(col);
 });
 const caption=group('trend-caption',hint);
 if(metric===-1)caption.append(group('trend-key',node('span','','Nhập'),node('span','','Xuất')));
 panel.append(heading,group('trend-frame',axis,bars),caption);
 return panel;
}
