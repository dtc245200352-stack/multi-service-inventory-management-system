"""Exercise the actual browser calculation and inspect the generated Excel file."""
import io
import subprocess
from pathlib import Path
import zipfile
import xml.etree.ElementTree as ET

source = r"""
import { workbook, stockBalance } from './src/Orders.Service/wwwroot/statistics.mjs';
import { rangeFor, trendBuckets } from './src/Orders.Service/wwwroot/trends.mjs';
import { orderReceipt, stockReceipt } from './src/Orders.Service/wwwroot/receipts.mjs';
import assert from 'node:assert/strict';

assert.deepEqual(rangeFor('previous',new Date(2024,2,31)),['2024-02-01','2024-02-29']);
assert.deepEqual(rangeFor('7',new Date(2026,0,3)),['2025-12-28','2026-01-03']);
const from=new Date(2026,2,7),end=new Date(2026,2,10);
const events=[
 {createdAt:+from,status:'Accepted',totalVnd:420},
 {createdAt:+from+100,status:'Cancelled',totalVnd:420},
 {createdAt:+end-1,status:'Rejected',totalVnd:30},
 {createdAt:+end,status:'Accepted',totalVnd:680}
];
assert.deepEqual(trendBuckets(from,end,events,true).bins.map(b=>b.values),[[2,420],[0,0],[1,0]]);
const movement=[{createdAt:+from,delta:6},{createdAt:+from,delta:-2},{createdAt:+end,delta:8}];
assert.deepEqual(trendBuckets(from,end,movement,false).bins.map(b=>b.values),[[6,2],[0,0],[0,0]]);
const long=trendBuckets(from,new Date(2027,2,10),events,true);
assert(long.bins.length<=31);
assert.equal(long.bins.reduce((n,x)=>n+x.values[1],0),1100);

const order={status:'Accepted',requestedItems:[{productId:'p',quantity:2}],totalVnd:400,
 lines:[{productId:'p',name:'Tên đã lưu',priceVnd:200,sku:'ABC'}]};
const receipt=orderReceipt(order,[{id:'p',priceVnd:500,name:'Tên mới'}],'Đã chấp nhận');
assert.equal(receipt.rows[0][1],'Tên đã lưu');
assert.equal(receipt.rows[0][4],'400 ₫');
assert.equal(orderReceipt({...order,status:'Cancelled'},[],'Đã hủy').totals.length,1);
assert.equal(orderReceipt({...order,status:'Rejected',lines:[]},[],'Đã từ chối').rows[0][1],'p');
const intake=stockReceipt([{kind:'in',delta:2,unitCost:300},{kind:'in',delta:1,unitCost:200}]);
assert.deepEqual(intake.totals,[['Tổng số lượng','3'],['Tổng tiền nhập','800 ₫']]);
const dispatch=stockReceipt([{kind:'out',delta:-3},{kind:'out',delta:-1}]);
assert.equal(dispatch.title,'Phiếu xuất kho');
assert.deepEqual(dispatch.totals,[['Tổng số lượng','4']]);
assert.equal(stockReceipt([{kind:'count',before:3,after:1,delta:-2}]).rows[0][4],'-2');

const products = [{id:'p', stock:17, version:3}];
const rows = [[11,5],[12,-3],[13,2],[14,3]].map(([createdAt,delta])=>({productId:'p',createdAt,delta}));
const [item] = stockBalance(products,products,rows,14);
assert.deepEqual([item.open,item.incoming,item.outgoing,item.close],[10,7,3,14]);
assert.throws(()=>stockBalance(products,[{...products[0],version:4}],rows,14));
const output=workbook([['Mã hàng','Tồn cuối'],['=A1&B2 <kiểm kê>',item.close]],{heading:'Kho & bán hàng',total:['Tổng',14]});
process.stdout.write(Buffer.from(await output.arrayBuffer()));
"""
content = subprocess.check_output(['node','--input-type=module','-e',source],cwd=Path(__file__).resolve().parents[1])
with zipfile.ZipFile(io.BytesIO(content)) as book:
    assert book.testzip() is None
    assert len(book.namelist()) == 6
    for filename in book.namelist():
        ET.fromstring(book.read(filename))
    sheet = ET.fromstring(book.read('xl/worksheets/sheet1.xml'))
    assert [t.text for t in sheet.iterfind('.//{*}t')] == ['Kho & bán hàng','Mã hàng','Tồn cuối','=A1&B2 <kiểm kê>','Tổng']
    assert sheet.find('.//{*}pane').get('topLeftCell') == 'A3'
    assert sheet.find('.//{*}autoFilter').get('ref') == 'A2:B3'
    assert sheet.find('.//{*}mergeCell').get('ref') == 'A1:B1'
    assert sheet.findall('.//{*}c')[-1].get('t') == 'n'
    assert not sheet.findall('.//{*}f')
    assert sheet.find('.//{*}v').text == '14'
print('PASS: date ranges, trends, receipt totals, historical prices, balances, Excel filters, styles and literal text')
