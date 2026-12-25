#!/usr/bin/env python3
"""Measure real concurrent sales in an isolated local store. Never target a running store."""
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import argparse
import json
import math
import tempfile
import time
from rehearse import Client, Services


def run(services, data, count, workers):
    credentials = json.loads((data/'demo-accounts.json').read_text())
    admin = Client(services.base, 'admin', credentials['Admin'])
    clients = [Client(services.base, 'sales', credentials['Sales']) for _ in range(workers)]
    initial = count // 2
    status, product = admin.call('/products', 'POST', dict(sku='LOAD',name='Tải thử',priceVnd=1000,initialStock=initial))
    assert status == 201
    body = dict(customerName='Kiểm thử tải',items=[dict(productId=product['id'],quantity=1,expectedPriceVnd=1000)])

    def submit(worker):
        batch = []
        for index in range(worker, count, workers):
            start = time.perf_counter()
            status, value = clients[worker].call('/orders','POST',body,f'load-{index:06}')
            ms = (time.perf_counter()-start)*1000
            if status not in (201,202):
                raise RuntimeError(f'Order {index} returned HTTP {status}')
            batch.append((value['id'], ms))
        return batch

    started = time.perf_counter()
    with ThreadPoolExecutor(max_workers=workers) as pool:
        results = [row for batch in pool.map(submit, range(workers)) for row in batch]
    elapsed = time.perf_counter()-started
    assert len({r[0] for r in results}) == count
    deadline = time.monotonic()+60
    while True:
        summary = admin.call('/dashboard')[1]['orders']
        if not summary['pending'] or time.monotonic()>=deadline:
            break
        time.sleep(.25)
    assert summary['accepted']==initial and summary['rejected']==count-initial and summary['total']==count, summary
    stock = next(p for p in admin.call('/products')[1] if p['id']==product['id'])['stock']
    assert stock==0
    status, audit = admin.call('/system/reconciliation')
    assert status==200 and audit['matched']==count and not audit['differences'], audit
    times = sorted(ms for _,ms in results)
    print(json.dumps(dict(orders=count, workers=workers, accepted=initial, rejected=count-initial, stock=stock,
        matched=audit['matched'], seconds=round(elapsed,2), requestsPerSecond=round(count/elapsed,2),
        p50Ms=round(times[math.ceil(count*.50)-1],2), p95Ms=round(times[math.ceil(count*.95)-1],2),
        p99Ms=round(times[math.ceil(count*.99)-1],2)), ensure_ascii=False), flush=True)


if __name__=='__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--orders',type=int,default=100,choices=(100,500,1000))
    parser.add_argument('--workers',type=int,default=12,choices=range(1,33))
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix='stockflow-load-') as tmp:
        services = Services(Path(tmp))
        data = Path(tmp)/'shop'
        try:
            services.start(data)
            run(services,data,args.orders,args.workers)
        finally:
            services.stop()
