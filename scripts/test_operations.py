#!/usr/bin/env python3
"""Cross-service operations checks. Only use runner-created disposable databases."""
import json
from pathlib import Path
import sqlite3
import tempfile
import time
from rehearse import Client, Services


def check(condition, title):
    if not condition:
        raise AssertionError(title)
    print('PASS:', title, flush=True)


def verify(services, data):
    credentials = json.loads((data/'demo-accounts.json').read_text())
    admin = Client(services.base, 'admin', credentials['Admin'])
    sales = Client(services.base, 'sales', credentials['Sales'])
    _, product = admin.call('/products', 'POST', dict(sku='OPS', name='Sản phẩm thử', priceVnd=23000, initialStock=20))
    pid = product['id']
    body = dict(customerName='Khách kiểm tra', items=[dict(productId=pid, quantity=2)])
    status, order = sales.call('/orders', 'POST', body, 'trace-order')
    check(status == 201 and order['status'] == 'Accepted', 'Order accepted')
    check(sales.call('/system/traces')[0] == 403, 'Tracing restricted to admin')
    _, traces = admin.call('/system/traces')
    spans = [r for r in traces['rows'] if r['orderId'] == order['id']]
    root = next(r for r in spans if r['operation'] == 'POST /orders')
    remote = {r['operation'] for r in spans if r['traceId'] == root['traceId'] and r['inventorySpan'] and r['inventoryMs'] is not None}
    check({'DeductStock', 'CheckStock'} <= remote, 'REST and both Inventory spans share a trace')
    check(traces['p95Ms'] >= 0 and traces['calls'] >= 2 and body['customerName'] not in json.dumps(traces, ensure_ascii=False),
          'RPC stats exclude customer names')

    oid = order['id']
    path = '/orders/'+oid
    retry = '/system/recovery/'+oid+'/retry'
    audit = '/system/reconciliation'
    check(all(sales.call(route)[0]==403 for route in ['/system/recovery', audit])
          and sales.call(retry, 'POST', {})[0]==403, 'Sales cannot run administrative recovery or reconciliation')
    check(admin.call(audit)[1]['matched']==1, 'Receipt and sale match')
    def adjust(delta):
        item = next(p for p in admin.call('/products')[1] if p['id']==pid)
        status, _ = admin.call('/products/'+pid+'/stock','PATCH',dict(delta=delta,version=item['version'],reason='Điều chỉnh thử'))
        assert status == 200

    adjust(1000000000-18)
    cancel = path+'/cancel'
    check(sales.call(cancel,'POST',dict(reason='Hủy thử nghiệm'))[0]==202, 'Return over capacity stays unconfirmed')
    issues = admin.call('/system/recovery')[1]
    check(len(issues)==1 and issues[0]['paused'] and issues[0]['code']=='FailedPrecondition',
          'Permanent failure pauses retries')
    sales.call(cancel,'POST',dict(reason='Hủy thử nghiệm'))
    check(admin.call('/system/recovery')[1][0]['failures']==1 and admin.call(audit)[1]['pending']==1,
          'Duplicate submission respects pause, incomplete transaction is classified separately')
    adjust(-2)
    check(admin.call(retry, 'POST', {})[0]==202, 'Admin resumes the original transaction')
    deadline = time.monotonic()+15
    while time.monotonic()<deadline and admin.call(path)[1]['status']!='Cancelled':
        time.sleep(.2)
    check(admin.call(path)[1]['status']=='Cancelled' and not admin.call('/system/recovery')[1]
          and admin.call(retry,'POST',{})[0]==409 and admin.call(audit)[1]['matched']==1,
          'Recovered return matches both movements and cannot be retried after completion')
    quoted = dict(customerName='Khách xem giá',items=[dict(productId=pid,quantity=1,expectedPriceVnd=22000)])
    status, rejected = sales.call('/orders', 'POST', quoted, 'old-quote')
    check(status == 201 and rejected['priceChanged'] and rejected['status']=='Rejected'
          and next(p for p in admin.call('/products')[1] if p['id']==pid)['stock']==1000000000,
          'Stale quote rejects the sale without deducting inventory')
    quoted['items'][0]['expectedPriceVnd']=23000
    check(sales.call('/orders','POST',quoted,'old-quote')[0]==409, 'Changed price requires new confirmation')
    confirmed = sales.call('/orders','POST',quoted,'new-quote')[1]
    check(confirmed['totalVnd']==23000 and sales.call('/orders','POST',quoted,'new-quote')[1]['id']==confirmed['id']
          and admin.call(audit)[1]['matched']==3, 'Confirmed price is enforced with replay and reconciliation')
    # Inject inconsistencies in this disposable fixture only.
    with sqlite3.connect(data/'inventory/inventory.db') as db:
        db.execute("UPDATE StockMovements SET Delta=-3 WHERE OrderId=? AND Delta<0",(oid,))
        db.execute("INSERT INTO ReturnedOrders VALUES('orphan',0)")
    diff = admin.call(audit)[1]['differences']
    check({d['id'] for d in diff}=={oid,'orphan'}, 'Incorrect quantity and orphaned receipt identified')
    with sqlite3.connect(data/'inventory/inventory.db') as db:
        db.execute("DELETE FROM Deductions WHERE OrderId=?", (oid,))
    check(any('Thiếu biên nhận' in d['reason'] for d in admin.call(audit)[1]['differences']), 'Missing receipt identified')


if __name__ == '__main__':
    with tempfile.TemporaryDirectory(prefix='stockflow-operations-') as tmp:
        services = Services(Path(tmp))
        data = Path(tmp)/'shop'
        try:
            services.start(data)
            verify(services, data)
        finally:
            services.stop()
