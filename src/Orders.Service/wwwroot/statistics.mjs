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

// Single-sheet Open XML workbook. Text is always an inline string, including values starting with '='.
const utf8=new TextEncoder();
const escapeText=value=>String(value??'').replace(/[\x00-\x08\x0b\x0c\x0e-\x1f]/g,'').replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;');
const ns='http://schemas.openxmlformats.org/';
const rel=ns+'officeDocument/2006/relationships';
function link(type,target){
 return '<Relationships xmlns="'+ns+'package/2006/relationships"><Relationship Id="rId1" Type="'+rel+'/'+type+'" Target="'+target+'"/></Relationships>';
}
export function workbook(rows){
 const sheet=rows.map((row,i)=>'<row r="'+(i+1)+'">'+row.map(x=>typeof x==='number'&&Number.isSafeInteger(x)
  ?'<c t="n"><v>'+x+'</v></c>':'<c t="inlineStr"><is><t xml:space="preserve">'+escapeText(x)+'</t></is></c>').join('')+'</row>').join('');
 return zip({
  '[Content_Types].xml':'<Types xmlns="'+ns+'package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>',
  '_rels/.rels':link('officeDocument','xl/workbook.xml'),
  'xl/workbook.xml':'<workbook xmlns="'+ns+'spreadsheetml/2006/main" xmlns:r="'+rel+'"><sheets><sheet name="Stockflow" sheetId="1" r:id="rId1"/></sheets></workbook>',
  'xl/_rels/workbook.xml.rels':link('worksheet','worksheets/sheet1.xml'),
  'xl/worksheets/sheet1.xml':'<worksheet xmlns="'+ns+'spreadsheetml/2006/main"><cols><col min="1" max="3" width="38" customWidth="1"/><col min="4" max="7" width="25" customWidth="1"/></cols><sheetData>'+sheet+'</sheetData></worksheet>'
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
export function exportSheet(filename,rows){
 const url=URL.createObjectURL(workbook(rows)),a=document.createElement('a');
 a.href=url;a.download=filename+'.xlsx';a.click();setTimeout(()=>URL.revokeObjectURL(url),60000);
}
