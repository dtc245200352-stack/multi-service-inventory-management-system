"""Exercise the actual browser calculation and inspect the generated Excel file."""
import io
import subprocess
from pathlib import Path
import zipfile
import xml.etree.ElementTree as ET

source = r"""
import { workbook, stockBalance } from './src/Orders.Service/wwwroot/statistics.mjs';
import assert from 'node:assert/strict';
const products = [{id:'p', stock:17, version:3}];
const rows = [[11,5],[12,-3],[13,2],[14,3]].map(([createdAt,delta])=>({productId:'p',createdAt,delta}));
const [item] = stockBalance(products,products,rows,14);
assert.deepEqual([item.open,item.incoming,item.outgoing,item.close],[10,7,3,14]);
assert.throws(()=>stockBalance(products,[{...products[0],version:4}],rows,14));
const output=workbook([['Mã hàng','Tồn cuối'],['=A1&B2 <kiểm kê>',item.close]]);
process.stdout.write(Buffer.from(await output.arrayBuffer()));
"""
content = subprocess.check_output(['node','--input-type=module','-e',source],cwd=Path(__file__).resolve().parents[1])
with zipfile.ZipFile(io.BytesIO(content)) as book:
    assert book.testzip() is None
    assert len(book.namelist()) == 5
    for filename in book.namelist():
        ET.fromstring(book.read(filename))
    sheet = ET.fromstring(book.read('xl/worksheets/sheet1.xml'))
    assert [t.text for t in sheet.iterfind('.//{*}t')] == ['Mã hàng','Tồn cuối','=A1&B2 <kiểm kê>']
    assert not sheet.findall('.//{*}f')
    assert sheet.find('.//{*}v').text == '14'
print('PASS: opening and closing quantities, concurrent changes, workbook CRC, XML, literal text and numeric cells')
