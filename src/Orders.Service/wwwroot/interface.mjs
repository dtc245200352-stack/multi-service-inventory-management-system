const paths={
 dashboard:'M3 3h7v7H3z M14 3h7v7h-7z M3 14h7v7H3z M14 14h7v7h-7z',
 alerts:'M12 3 2 21h20L12 3z M12 9v5 M12 17v.4',
 products:'M12 2 3 7v10l9 5 9-5V7z M3 7l9 5 9-5 M12 12v10 M7.5 4.5l9 5',
 category:'M3 3h7v7H3z M14 3h7v7h-7z M3 14h7v7H3z M14 17.5h7 M17.5 14v7',
 supplier:'M2 17V5h12v12H8 M14 9h4l4 5v3h-1 M14 17h3 M2 17h2 M4 18a2 2 0 1 0 4 0 2 2 0 1 0-4 0 M17 18a2 2 0 1 0 4 0 2 2 0 1 0-4 0',
 stock:'M2 21V8l10-6 10 6v13H2z M6 21V10h12v11 M6 14h12 M6 18h12',
 in:'M12 2v13 M7 10l5 5 5-5 M4 15v6h16v-6',
 out:'M12 15V2 M7 7l5-5 5 5 M4 15v6h16v-6',
 count:'M9 5H5v16h14V5h-4 M9 3h6v4H9z M8 14l3 3 5-6',
 ledger:'M3 4v5h5 M3 9a9.5 9.5 0 1 1 .5 8 M12 7v6l3 2',
 create:'M2 3h3l3 13h11l3-9H6 M9 20h1 M18 20h1 M14 3v8 M10 7h8',
 orders:'M5 3h14v18l-3-2-4 2-4-2-3 2z M9 8h6 M9 12h6',
 customer:'M3 21v-2a6 5 0 0 1 12 0v2 M5 7a4 4 0 1 0 8 0 4 4 0 1 0-8 0 M17 4q6 3 0 7 M17 14q5 1 4 7',
 balance:'M4 20V10h3v10z M11 20V4h3v16z M18 20v-7h3v7z',
 sales:'M3 3v18h18 M7 14l4-5 4 3 6-7',
 staff:'M2 21a7 6 0 0 1 14 0 M5 7a4 4 0 1 0 8 0 4 4 0 1 0-8 0 M16 12l2 2 4-5',
 activity:'M2 12h5l3-9 4 18 3-9h5',
 recovery:'M4 11a8 8 0 1 1 2 6 M4 5v6h6 M12 8v5 M12 16v.2',
 reconciliation:'M4 6h16 M16 2l4 4-4 4 M20 18H4 M8 14l-4 4 4 4',
 traces:'M3 5h6v5H3z M15 14h6v5h-6z M6 10v6h9 M15 4v5h6V4z M9 7h6',
 services:'M3 4h18v6H3z M3 14h18v6H3z M6 7h1 M6 17h1',
 settings:'M9 3h6l.5 2.5 2 1.2 2.5-.5 2 4-2 1.6v2.4l1.5 1.6-2.5 4-2.3-.9-2 1.1-.7 2H9l-.8-2.6-2-1.1-2.4.6-2-4 2-1.6V11L2 9.5l2.4-4 2.2 1 2-1.3z M8.5 12a3.5 3.5 0 1 0 7 0 3.5 3.5 0 1 0-7 0',
 bell:'M5 11a7 7 0 0 1 14 0v3l2 3H3l2-3z M10 20q2 3 4 0 M12 2v2',
 panel:'M3 4h18v16H3z M9 4v16', menu:'M3 6h18M3 12h18M3 18h18',
 eye:'M2 12Q12-3 22 12 12 27 2 12z M9 12a3 3 0 1 0 6 0 3 3 0 1 0-6 0',
 hide:'M3 3l18 18M9 5q7-2 13 7l-3 4M6 7l-4 5q6 9 14 6 M10 10q-2 5 4 4',
 lock:'M5 10h14v11H5z M8 10V7a4 4 0 0 1 8 0v3 M12 14v3',
 user:'M4 21a8 6 0 0 1 16 0 M8 7a4 4 0 1 0 8 0 4 4 0 1 0-8 0',
 refresh:'M20 3v6h-6 M4 21v-6h6 M20 9a8.5 8.5 0 0 0-16 0 M4 15a8.5 8.5 0 0 0 16 0',
 edit:'M15 5l4 4 M4 20l5-1L21 7l-4-4L5 15z',check:'M4 12l5 5L20 6',
 arrow:'M4 12h16 M14 6l6 6-6 6',down:'M6 9l6 6 6-6',cross:'M6 6l12 12M6 18 18 6',
 logout:'M10 3H4v18h6 M10 12h12 M17 7l5 5-5 5',sort:'M7 20V4l-4 4M17 4v16l4-4',
 print:'M6 9V3h12v6 M6 17H3V9h18v8h-3 M6 14h12v7H6z M17 11.5h1',
 download:'M12 3v12 M7 10l5 5 5-5 M4 16v5h16v-5',
 boxOut:'M12 2 3 7v10l9 5 9-5V7z M3 7l9 5 9-5 M12 12v10',
};
export function icon(key){
 const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
 svg.setAttribute('viewBox','0 0 24 24');
 svg.setAttribute('class','icon');svg.setAttribute('aria-hidden','true');
 const path=document.createElementNS(svg.namespaceURI,'path');
 path.setAttribute('d',paths[key]);svg.append(path);return svg;
}
export const fold=value=>String(value).trim().toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g,'').replaceAll('đ','d');
export const collator=new Intl.Collator('vi',{numeric:true,sensitivity:'base'});
export function stockLevel(p,{low,high}){
 if(!p.isActive)return 'off';
 if(p.stock===0)return 'out';
 if(p.stock<=low)return 'low';
 return p.stock>=high?'high':'ok';
}
export function filterProducts(items,{query,level,sort,low,high,category=()=>''}){
 const match=fold(query);
 return items.filter(p=>{
  const status=stockLevel(p,{low,high});
  return (!level||level===status)&&fold([p.name,p.sku,category(p)].join(' ')).includes(match);
 }).sort((a,b)=>{
  const bySku=collator.compare(a.sku,b.sku);
  switch(sort){
   case 'name':return collator.compare(a.name,b.name)||bySku;
   case 'stock-up':return a.stock-b.stock||bySku;
   case 'stock-down':return b.stock-a.stock||bySku;
   case 'price-up':return a.priceVnd-b.priceVnd||bySku;
   case 'price-down':return b.priceVnd-a.priceVnd||bySku;
   default:return bySku;
  }
 });
}

export function initControls($,navigate){
 for(const el of document.querySelectorAll('[data-icon]'))el.prepend(icon(el.dataset.icon));
 const root=$('app-root'),mobile=matchMedia('(max-width: 960px)'),trigger=$('menu-toggle'),drawer=$('sidebar');
 const account=$('account');
 let compact=false;
 try{compact=localStorage.getItem('stockflow:compact')==='true';}catch{}
 const close=()=>{
  root.classList.remove('drawer-open');
  root.classList.toggle('compact',compact&&!mobile.matches);
  trigger.setAttribute('aria-expanded',String(!mobile.matches&&!compact));
  trigger.setAttribute('aria-label',mobile.matches?'Mở menu':compact?'Mở rộng menu':'Thu gọn menu');
  if(compact&&!mobile.matches)drawer.querySelectorAll('details').forEach(section=>section.open=true);
  drawer.inert=mobile.matches;
  document.querySelector('.shell').inert=false;
  account.open=false;
 };
 trigger.onclick=()=>{
  if(!mobile.matches){
   compact=!compact;
   try{localStorage.setItem('stockflow:compact',String(compact));}catch{}
   close();return;
  }
  root.classList.add('drawer-open');trigger.setAttribute('aria-expanded','true');
  drawer.inert=false;document.querySelector('.shell').inert=true;
  $('close-menu').focus();
 };
 const dismiss=()=>{close();trigger.focus();};
 $('backdrop').onclick=$('close-menu').onclick=dismiss;
 mobile.addEventListener('change',close);close();
 document.addEventListener('click',event=>{if(!account.contains(event.target)||event.target.closest('.account-actions'))account.open=false;});
 document.addEventListener('keydown',event=>{
  if(event.key!=='Escape'||document.querySelector('dialog[open]'))return;
  if(root.classList.contains('drawer-open'))dismiss();
  else if(account.open){account.open=false;account.querySelector('summary').focus();}
 });
 $('toggle-password').onclick=()=>{
  const input=$('password'),hidden=input.type==='password';
  input.type=hidden?'text':'password';
  $('toggle-password').replaceChildren(icon(hidden?'hide':'eye'));
  $('toggle-password').setAttribute('aria-label',hidden?'Ẩn mật khẩu':'Hiện mật khẩu');
 };
 for(const el of document.querySelectorAll('[data-go]'))el.onclick=event=>{event.preventDefault();$('notice').hidden=true;navigate(el.dataset.go);};
 return close;
}
