// A version change during pagination would mix two different warehouse states.
export function stockBalance(before,after,rows,until){
 const versions=new Map(before.map(p=>[p.id,p.version]));
 if(before.length!==after.length||after.some(p=>p.version!==versions.get(p.id)))
  throw Error('Kho vừa thay đổi trong khi tổng hợp. Bấm Xem thống kê để tải lại.');
 const data=new Map(after.map(p=>[p.id,{...p,open:p.stock,close:p.stock,incoming:0,outgoing:0,volume:0}]));
 for(const {productId,createdAt,delta} of rows){
  const item=data.get(productId);
  item.open-=delta;
  if(createdAt>=until)item.close-=delta;
  else{
   item.volume+=Math.abs(delta);
   if(delta>0)item.incoming+=delta;
   else item.outgoing-=delta;
  }
 }
 return [...data.values()];
}

// Text stays literal even if a user enters a value beginning with "=".
const utf8=new TextEncoder();
const escapeText=value=>String(value??'').replace(/[\x00-\x08\x0b\x0c\x0e-\x1f]/g,'').replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;');
const ns='http://schemas.openxmlformats.org/';
const rel=ns+'officeDocument/2006/relationships';
const main=ns+'spreadsheetml/2006/main';
function links(items){
 return '<Relationships xmlns="'+ns+'package/2006/relationships">'+items.map(([type,target],i)=>
  '<Relationship Id="rId'+(i+1)+'" Type="'+rel+'/'+type+'" Target="'+target+'"/>').join('')+'</Relationships>';
}
const styles=`<styleSheet xmlns="${main}">
 <fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><color rgb="FFFFFFFF"/><sz val="11"/><name val="Calibri"/></font></fonts>
 <fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FF087862"/><bgColor indexed="64"/></patternFill></fill></fills>
 <borders count="1"><border/></borders>
 <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
 <cellXfs count="4">
  <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
  <xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/>
  <xf numFmtId="3" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
  <xf numFmtId="3" fontId="1" fillId="2" borderId="0" xfId="0" applyNumberFormat="1" applyFont="1" applyFill="1"/>
 </cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
</styleSheet>`;
export function workbook(rows,{heading='',total=null}={}){
 const header=heading?2:1;
 const data=heading?[[heading],...rows]:[...rows];
 const end=data.length,last=String.fromCharCode(64+rows[0].length);
 if(total)data.push(total);
 const sheet=data.map((row,i)=>{
  const bold=i+1<=header||i>=end;
  return '<row r="'+(i+1)+'"'+(bold?' ht="23" customHeight="1"':'')+'>'+row.map(x=>{
   const numeric=typeof x==='number'&&Number.isSafeInteger(x);
   const style=(bold?1:0)+(numeric?2:0);
   return '<c s="'+style+'" '+(numeric?'t="n"><v>'+x+'</v>':'t="inlineStr"><is><t xml:space="preserve">'+escapeText(x)+'</t></is>')+'</c>';
  }).join('')+'</row>';
 }).join('');
 const widths=rows[0].map(title=>Math.max(15,title.length+6));
 for(const row of rows)row.forEach((v,i)=>{widths[i]=Math.min(55,Math.max(widths[i],String(v??'').length+4));});
 const cols=widths.map((w,i)=>`<col min="${i+1}" max="${i+1}" width="${w}" customWidth="1"/>`).join('');
 const filter=end>header?`<autoFilter ref="A${header}:${last}${end}"/>`:'';
 const merged=heading?`<mergeCells count="1"><mergeCell ref="A1:${last}1"/></mergeCells>`:'';
 return zip({
  '[Content_Types].xml':'<Types xmlns="'+ns+'package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>',
  '_rels/.rels':links([['officeDocument','xl/workbook.xml']]),
  'xl/workbook.xml':'<workbook xmlns="'+main+'" xmlns:r="'+rel+'"><sheets><sheet name="Stockflow" sheetId="1" r:id="rId1"/></sheets></workbook>',
  'xl/_rels/workbook.xml.rels':links([['worksheet','worksheets/sheet1.xml'],['styles','styles.xml']]),
  'xl/styles.xml':styles,
  'xl/worksheets/sheet1.xml':`<worksheet xmlns="${main}"><sheetViews><sheetView workbookViewId="0"><pane ySplit="${header}" topLeftCell="A${header+1}" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews><cols>${cols}</cols><sheetData>${sheet}</sheetData>${filter}${merged}</worksheet>`
 });
}
const u16=n=>[n&255,(n>>>8)&255];
const u32=n=>[...u16(n),...u16(n>>>16)];
function zip(files){
 const parts=[],central=[];
 let offset=0;
 for(const [path,xml] of Object.entries(files)){
  const name=utf8.encode(path),data=utf8.encode(xml);
  let crc=0xffffffff;
  for(const b of data){
   crc^=b;
   for(let i=0;i<8;i++)crc=(crc>>>1)^((crc&1)?0xedb88320:0);
  }
  const header=[...u16(20),...u16(0),...u16(0),...u16(0),...u16(33),...u32(~crc),...u32(data.length),...u32(data.length),...u16(name.length),...u16(0)];
  const local=Uint8Array.from([...u32(0x04034b50),...header,...name]);
  parts.push(local,data);
  central.push(...u32(0x02014b50),...u16(20),...header,...Array(10).fill(0),...u32(offset),...name);
  offset+=local.length+data.length;
 }
 const n=Object.keys(files).length;
 return new Blob([...parts,Uint8Array.from(central),Uint8Array.from([...u32(0x06054b50),...u32(0),...u16(n),...u16(n),...u32(central.length),...u32(offset),...u16(0)])],
  {type:'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'});
}
export function exportSheet(filename,rows,options){
 const url=URL.createObjectURL(workbook(rows,options)),a=document.createElement('a');
 a.href=url;a.download=filename+'.xlsx';a.click();setTimeout(()=>URL.revokeObjectURL(url),60000);
}
