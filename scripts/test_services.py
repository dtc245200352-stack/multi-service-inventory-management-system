#!/usr/bin/env python3
"""Exercise independently managed processes using temporary ports, credentials and databases."""
from contextlib import ExitStack
import json
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import time
from urllib.error import URLError
from urllib.request import urlopen

from rehearse import Client, ROOT


def wait_for(check, description, timeout=25):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        try:
            if check():
                print('PASS:', description, flush=True)
                return
        except (URLError, TimeoutError, ConnectionError):
            pass
        time.sleep(.2)
    raise AssertionError(description)


def alive(url):
    with urlopen(url, timeout=3) as response:
        return response.status == 200


def verify(data, log):
    with ExitStack() as sockets:
        ports = []
        for _ in range(3):
            s = sockets.enter_context(socket.socket())
            s.bind(('127.0.0.1', 0))
            ports.append(str(s.getsockname()[1]))
    port, grpc, health = ports
    base = 'http://localhost:' + port
    warehouse = 'http://localhost:' + health
    processes = {}

    def start(service):
        processes[service] = subprocess.Popen([
            sys.executable, str(ROOT/'scripts/run.py'), '--service', service, '--data-dir', str(data),
            '--port', port, '--grpc-port', grpc, '--health-port', health
        ], cwd=ROOT, stdout=log, stderr=subprocess.STDOUT)

    def stop(service):
        process = processes.pop(service)
        process.terminate()
        assert process.wait(timeout=20) == 0, service + ' stopped unexpectedly'

    try:
        start('orders')
        wait_for(lambda: alive(base+'/health'), 'Orders starts without Inventory')
        credentials = (data/'demo-accounts.json').read_text()
        admin = Client(base, 'admin', json.loads(credentials)['Admin'])
        assert admin.call('/health/ready')[0] == 503
        for _ in range(3):
            assert admin.call('/products')[0] == 503
        circuit = admin.call('/services')[1]['circuit']
        assert circuit['state'] == 'Open' and circuit['consecutiveFailures'] == 3
        assert circuit['blockedCalls'] >= 1
        print('PASS: readiness reports 503 and the breaker blocks calls after three failures')
        start('inventory')
        wait_for(lambda: alive(warehouse+'/health'), 'Inventory starts separately')
        wait_for(lambda: alive(base+'/health/ready'), 'Breaker allows recovery after cooldown')
        circuit = admin.call('/services')[1]['circuit']
        assert circuit['state'] == 'Closed'
        for _ in range(4):
            assert admin.call('/products/00000000-0000-0000-0000-000000000000/movements')[0] == 404
        assert admin.call('/services')[1]['circuit']['blockedCalls'] == circuit['blockedCalls']
        print('PASS: business errors do not open the circuit')
        product = next(p for p in admin.call('/products')[1] if p['stock'] > 0)
        stop('inventory')
        assert alive(base+'/health')
        for _ in range(3):
            assert admin.call('/products')[0] == 503
        body = {'customerName':'Đơn thử gián đoạn', 'items':[{'productId':product['id'], 'quantity':1}]}
        status, order = admin.call('/orders', 'POST', body, 'offline-order')
        assert status == 202 and order['status'] == 'Pending'
        path = '/orders/' + order['id']
        assert admin.call(path)[1]['status'] == 'Pending'
        assert admin.call('/services')[1]['circuit']['state'] == 'Open'
        print('PASS: Orders saves and reads Pending orders while calls to Inventory are blocked')
        start('inventory')
        wait_for(lambda: admin.call(path)[1]['status'] == 'Accepted', 'Worker automatically recovers the order')
        assert admin.call('/orders', 'POST', body, 'offline-order')[1]['id'] == order['id']
        products = admin.call('/products')[1]
        assert next(p for p in products if p['id']==product['id'])['stock'] == product['stock']-1
        assert admin.call('/services')[1]['circuit']['state'] == 'Closed'
        print('PASS: replay deducts no additional stock')
        stop('orders')
        assert alive(warehouse+'/health')
        start('orders')
        wait_for(lambda: alive(base+'/health/ready'), 'Orders can restart while Inventory stays up')
        assert (data/'demo-accounts.json').read_text() == credentials
        assert admin.call(path)[1]['status'] == 'Accepted'
    finally:
        for service in list(processes):
            stop(service)


if __name__ == '__main__':
    with tempfile.TemporaryDirectory(prefix='stockflow-independent-') as temp:
        with tempfile.TemporaryFile('w+') as log:
            try:
                verify(Path(temp), log)
            except Exception:
                log.seek(0)
                print(log.read()[-3500:])
                raise
    print('ALL INDEPENDENT SERVICE CHECKS PASSED')
