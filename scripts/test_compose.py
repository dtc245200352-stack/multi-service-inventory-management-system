#!/usr/bin/env python3
"""Run an isolated end-to-end check against freshly built Stockflow containers."""
import json
import os
import subprocess
import time
import uuid
from urllib.request import urlopen

from rehearse import Client, ROOT

PROJECT = 'stockflow-test-' + uuid.uuid4().hex[:12]


def compose(*args, capture=False):
    result = subprocess.run(
        ['docker', 'compose', '-f', 'compose.yaml', '-p', PROJECT, *args],
        cwd=ROOT, env={**os.environ, 'STOCKFLOW_PORT': '0', 'STOCKFLOW_SEED': 'true'},
        stdout=subprocess.PIPE if capture else None, text=True, check=True)
    return result.stdout.strip() if capture else None


def check(condition, description):
    if not condition:
        raise RuntimeError(description)
    print('PASS:', description, flush=True)


def base_url():
    address = compose('port', 'orders', '5180', capture=True)
    if not address.startswith('127.0.0.1:'):
        raise RuntimeError('Expected a local-only HTTP port.')
    return 'http://' + address


def credentials():
    # Capture only to memory. Never print account credentials or compose environment values.
    raw = compose('exec', '-T', 'orders', 'cat', '/state/demo-accounts.txt', capture=True)
    return dict(line.split() for line in raw.splitlines())


def verify():
    url = base_url()
    with urlopen(url + '/health/ready', timeout=5) as response:
        check(response.status == 200, 'Order API reaches Inventory over gRPC')
    with urlopen(url, timeout=5) as response:
        check(b'Stockflow' in response.read(), 'Web client is published')
    for service in ('orders', 'inventory'):
        check(compose('exec', '-T', service, 'id', '-u', capture=True) != '0', service + ' runs without root')
    ids = compose('ps', '-q', capture=True).splitlines()
    mounts = {}
    for container in ids:
        info = json.loads(subprocess.check_output(['docker', 'inspect', container]))[0]
        service = info['Config']['Labels']['com.docker.compose.service']
        mounts[service] = {m['Destination']: m for m in info['Mounts']}
        if service == 'inventory':
            check(not info['HostConfig']['PortBindings'], 'No host port for Inventory')
    check(mounts['orders']['/state']['Name'] != mounts['inventory']['/state']['Name'] and
          not mounts['orders']['/shared']['RW'], 'Separate database volumes and read-only key for Orders')
    accounts = credentials()
    admin, warehouse, sales = [Client(url, user, accounts[user]) for user in ('admin', 'warehouse', 'sales')]
    status, item = warehouse.call('/products', 'POST', {
        'sku': 'QA-DOCKER', 'name': 'Sản phẩm kiểm thử', 'initialStock': 5, 'priceVnd': 12000})
    check(status == 201, 'Warehouse creates a product')
    path = '/products/' + item['id']
    body = {'customerName': 'Khách kiểm thử', 'items': [{'productId': item['id'], 'quantity': 2}]}

    def stock(client):
        return next(p['stock'] for p in client.call('/products')[1] if p['id'] == item['id'])

    check(sales.call('/staff')[0] == 403 and warehouse.call('/orders', 'POST', body, 'blocked-qa')[0] == 403,
          'Role checks enforced by API')
    status, order = sales.call('/orders', 'POST', body, 'accepted-qa')
    check(status == 201 and order['status'] == 'Accepted' and order['totalVnd'] == 24000 and stock(admin) == 3,
          'Accepted order deducts inventory')
    check(sales.call('/orders', 'POST', body, 'accepted-qa')[1]['id'] == order['id'] and stock(admin) == 3,
          'Replay does not deduct twice')
    too_many = {**body, 'items': [{'productId': item['id'], 'quantity': 4}]}
    check(sales.call('/orders', 'POST', too_many, 'rejected-qa')[1]['status'] == 'Rejected' and stock(admin) == 3,
          'Insufficient stock is rejected without a deduction')
    compose('stop', 'inventory')
    status, pending = sales.call('/orders', 'POST', body, 'recovery-qa')
    check(status == 202 and pending['status'] == 'Pending' and
          not admin.call('/dashboard')[1]['inventoryAvailable'], 'Order remains pending during Inventory outage')
    compose('up', '-d', '--no-build', '--wait', '--wait-timeout', '90', 'inventory')
    deadline = time.monotonic() + 60
    while time.monotonic() < deadline:
        if sales.call('/orders/' + pending['id'])[1]['status'] == 'Accepted':
            break
        time.sleep(1)
    check(sales.call('/orders/' + pending['id'])[1]['status'] == 'Accepted' and stock(admin) == 1,
          'Pending order recovered once')
    status, cancelled = sales.call('/orders/' + order['id'] + '/cancel', 'POST', {'reason': 'Khách đổi ý'})
    check(status == 200 and cancelled['status'] == 'Cancelled' and stock(admin) == 3, 'Cancellation returns stock')
    compose('down')
    compose('up', '-d', '--no-build', '--wait', '--wait-timeout', '90')
    check(credentials() == accounts, 'Initial accounts persist after recreation')
    admin = Client(base_url(), 'admin', accounts['admin'])
    check(stock(admin) == 3 and admin.call('/orders/' + order['id'])[1]['status'] == 'Cancelled' and
          admin.call('/dashboard')[1]['orders']['total'] == 3 and admin.call(path + '/movements')[1]['total'] == 4,
          'Both SQLite databases and stock history persist after recreation')


if __name__ == '__main__':
    print('Isolated Compose project:', PROJECT, flush=True)
    compose('config', '--quiet')
    try:
        compose('up', '-d', '--build', '--wait', '--wait-timeout', '90')
        verify()
    finally:
        # Only remove the volumes and images in this run's randomly named test project.
        compose('down', '--volumes', '--rmi', 'local')
    print('ALL COMPOSE CHECKS PASSED')
