#!/usr/bin/env python3
"""Cross-service operations checks. Only use runner-created disposable databases."""
import json
from pathlib import Path
import sqlite3
import tempfile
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


if __name__ == '__main__':
    with tempfile.TemporaryDirectory(prefix='stockflow-operations-') as tmp:
        services = Services(Path(tmp))
        data = Path(tmp)/'shop'
        try:
            services.start(data)
            verify(services, data)
        finally:
            services.stop()
