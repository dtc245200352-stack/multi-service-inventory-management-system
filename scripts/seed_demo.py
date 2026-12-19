#!/usr/bin/env python3
"""Build a Stockflow shop via REST/gRPC, then import its business rows offline."""
import argparse
import base64
import csv
import json
import random
import sqlite3
import tempfile
import time
import uuid
from collections import Counter
from contextlib import closing
from pathlib import Path

from rehearse import Client, ROOT, Services

DEMO = ROOT / 'demo'
DAY = 86_400_000
BATCH = 'stockflow-tech'
TABLES = {
    'orders': ('Customers', 'Orders', 'OrderEvents', 'Cancellations', 'AppLog'),
    'inventory': ('DirectoryEntries', 'Products', 'ProductEvents', 'WarehouseDocuments',
                  'StockMovements', 'DocumentLines', 'Deductions', 'ReturnedOrders', 'WarehouseLog'),
}


def read_csv(name):
    with (DEMO / name).open(encoding='utf-8', newline='') as stream:
        return list(csv.DictReader(stream))


def post(client, path, body, key=None):
    status, result = client.call(path, 'POST', body, key)
    if status not in (200, 201):
        raise RuntimeError(f'{path} trả về HTTP {status}: {result}')
    return result


def sales_plan(catalog):
    rng = random.Random(13)
    skus = list(catalog)
    rng.shuffle(skus)
    sold = Counter()
    orders = []
    accepted = 0
    for i in range(100):
        if i % 25 in (4, 13, 22):
            status = 'Rejected'
            items = {rng.choice(['AUR-02', 'VUE-04', 'CAM-02', 'NET-02']): 80}
        elif i % 25 in (7, 18):
            status = 'Cancelled'
            items = {rng.choice(['MOU-01', 'MEM-03', 'PWR-01']): rng.randint(1, 3)}
        else:
            status = 'Accepted'
            sku = skus[accepted % len(skus)]
            accepted += 1
            extras = rng.sample([s for s in skus if s != sku], rng.randrange(3))
            items = {s: rng.randint(1, 3) for s in [sku, *extras]}
            sold.update(items)
        orders.append((status, items))
    return orders, sold


def populate(data, base):
    credentials = json.loads((data / 'demo-accounts.json').read_text())
    warehouse = Client(base, 'warehouse', credentials['Warehouse'])
    sales = Client(base, 'sales', credentials['Sales'])
    catalog = {row['sku']: row for row in read_csv('products.csv')}
    plan, sold = sales_plan(catalog)
    ids = {}
    for group in read_csv('suppliers.csv'):
        category = post(warehouse, '/directory', {'kind': 'category', 'name': group['category']})
        supplier = post(warehouse, '/directory', {
            'kind': 'supplier', 'name': group['supplier'],
            'contact': group['contact'], 'address': group['city']})
        lines = []
        for sku, row in catalog.items():
            if not sku.startswith(group['prefix'] + '-'):
                continue
            image = (DEMO / 'images' / (sku + '.jpg')).read_bytes()
            price = int(row['price_vnd'])
            product = post(warehouse, '/products', {
                'sku': sku, 'name': row['name'], 'priceVnd': price, 'initialStock': 0,
                'unit': row['unit'], 'categoryId': category['id'],
                'image': 'data:image/jpeg;base64,' + base64.b64encode(image).decode()})
            ids[sku] = product['id']
            lines.append({'productId': product['id'], 'version': product['version'],
                          'quantity': int(row['closing_stock']) + sold[sku],
                          'unitCost': round(price * 0.72 / 1000) * 1000})
        post(warehouse, '/warehouse/documents', {
            'id': str(uuid.uuid4()), 'kind': 'in', 'supplierId': supplier['id'],
            'reason': 'Nhập hàng mẫu · ' + group['category'], 'lines': lines})

    customers = read_csv('customers.csv')
    for i, customer in enumerate(customers, 1):
        customer['id'] = post(sales, '/customers', {**customer, 'phone': f'000 000 {i:04d}'})['id']
    timeline = []
    for i, (status, items) in enumerate(plan):
        customer = customers[i % len(customers)]
        order = post(sales, '/orders', {
            'customerId': customer['id'], 'customerName': customer['name'],
            'items': [{'productId': ids[sku], 'quantity': qty} for sku, qty in items.items()]
        }, f'{BATCH}-{i:03d}')
        if status == 'Cancelled' and order['status'] == 'Accepted':
            order = post(sales, '/orders/' + order['id'] + '/cancel',
                         {'reason': 'Khách đề nghị đổi sản phẩm'})
        if order['status'] != status:
            raise RuntimeError(f"Đơn {i + 1}: cần {status}, nhận {order['status']}")
        timeline.append(order['id'])

    code, products = warehouse.call('/products')
    expected = {sku: int(row['closing_stock']) for sku, row in catalog.items()}
    if code != 200 or {p['sku']: p['stock'] for p in products if p['hasImage']} != expected:
        raise RuntimeError('Tồn cuối hoặc ảnh sản phẩm không khớp danh mục.')
    return timeline


def database(data, service):
    return data / service / (service + '.db')


def date_sample(data, timeline):
    """Only edit the isolated fixture after both services have stopped."""
    start = int(time.time() * 1000) - 29 * DAY
    with closing(sqlite3.connect(database(data, 'orders'))) as orders, \
            closing(sqlite3.connect(database(data, 'inventory'))) as stock, orders, stock:
        orders.execute('DELETE FROM StaffSessions')
        orders.execute("UPDATE AppLog SET CreatedAt=?, Actor='Bán hàng mẫu'", (start,))
        orders.execute("""UPDATE Orders SET CreatedById='demo-sales', CreatedByName='Bán hàng mẫu',
                       IdempotencyKey='demo-sales:' || substr(IdempotencyKey,instr(IdempotencyKey,':')+1)""")
        orders.execute("UPDATE OrderEvents SET ActorName='Bán hàng mẫu' WHERE ActorName='sales'")
        orders.execute("UPDATE Cancellations SET ActorId='demo-sales',ActorName='Bán hàng mẫu'")
        stock.execute("UPDATE WarehouseLog SET CreatedAt=?, Actor='Kho mẫu'", (start,))
        stock.execute("""UPDATE ProductEvents SET ActorId='demo-warehouse', ActorName='Kho mẫu',
                      CreatedAt=? + CASE WHEN Action='Created' THEN 0 ELSE 3600000 END""", (start + 60000,))
        stock.execute("""UPDATE StockMovements SET ActorId='demo-warehouse', ActorName='Kho mẫu',
                      CreatedAt=? + CASE WHEN Reason='Initial stock' THEN 0 ELSE 3600000 END
                      WHERE OrderId IS NULL""", (start + 60000,))
        for i, order_id in enumerate(timeline):
            at = start + DAY + i * (28 * DAY - 600000) // (len(timeline) - 1)
            args = (at, order_id)
            orders.execute("""UPDATE Orders SET CreatedAt=?1, UpdatedAt=?1 +
                           CASE WHEN Status='Cancelled' THEN 61000 ELSE 1000 END WHERE Id=?2""", args)
            orders.execute("""UPDATE OrderEvents SET CreatedAt=? + CASE Status WHEN 'Pending' THEN 0
                           WHEN 'Cancelling' THEN 60000 WHEN 'Cancelled' THEN 61000 ELSE 1000 END
                           WHERE OrderId=?""", args)
            orders.execute('UPDATE Cancellations SET UpdatedAt=?+61000 WHERE OrderId=?', args)
            stock.execute('UPDATE Deductions SET CreatedAt=?+500 WHERE OrderId=?', args)
            stock.execute('UPDATE ReturnedOrders SET ReturnedAt=?+60500 WHERE OrderId=?', args)
            stock.execute("""UPDATE StockMovements SET ActorId='demo-sales', ActorName='Bán hàng mẫu',
                          CreatedAt=? + CASE WHEN Delta<0 THEN 500 ELSE 60500 END WHERE OrderId=?""", args)


def has_sample(data):
    flags = []
    for service in TABLES:
        with closing(sqlite3.connect(database(data, service).as_uri() + '?mode=ro', uri=True)) as db:
            exists = db.execute("SELECT 1 FROM sqlite_master WHERE type='table' AND name='SampleImports'").fetchone()
            flags.append(bool(exists and db.execute('SELECT 1 FROM SampleImports WHERE Name=?', (BATCH,)).fetchone()))
    if flags[0] != flags[1]:
        raise ValueError('Hai cơ sở dữ liệu có lịch sử nạp mẫu khác nhau. Hãy kiểm tra bản sao lưu.')
    return all(flags)


def import_rows(target, sample):
    # Use rollback journals so the two database files commit together.
    with closing(sqlite3.connect(database(target, 'orders').as_uri() + '?mode=rw', uri=True)) as db:
        db.execute('ATTACH DATABASE ? AS stock', (database(target, 'inventory').as_uri() + '?mode=rw',))
        db.execute('PRAGMA foreign_keys=ON')
        schemas = {'orders': 'main', 'inventory': 'stock'}
        for service, schema in schemas.items():
            if db.execute(f'PRAGMA {schema}.journal_mode=DELETE').fetchone()[0] != 'delete':
                raise RuntimeError('Dừng Stockflow trước khi nạp mẫu.')
            db.execute(f'PRAGMA {schema}.synchronous=FULL')
            if target != sample:
                db.execute(f'ATTACH DATABASE ? AS src_{service}', (str(database(sample, service)),))
        with db:
            db.execute('BEGIN IMMEDIATE')
            for service, schema in schemas.items():
                db.execute(f'CREATE TABLE IF NOT EXISTS {schema}.SampleImports(Name TEXT PRIMARY KEY)')
                db.execute(f'INSERT INTO {schema}.SampleImports(Name) VALUES(?)', (BATCH,))
                if target != sample:
                    # Exclude staff, sessions, and store settings; old schemas can have a different column order.
                    for table in TABLES[service]:
                        columns = db.execute(f'PRAGMA src_{service}.table_info({table})')
                        names = ', '.join(f'"{row[1]}"' for row in columns)
                        db.execute(f'INSERT INTO {schema}.{table} ({names}) SELECT {names} FROM src_{service}.{table}')
                if db.execute(f'PRAGMA {schema}.foreign_key_check').fetchone():
                    raise ValueError('Liên kết dữ liệu không hợp lệ.')


def seed(target):
    target = target.resolve()
    existing = target.exists()
    if existing:
        if not (target / 'demo-accounts.json').is_file() or not all(
                database(target, service).is_file() for service in TABLES):
            raise ValueError('Chọn thư mục mới hoặc thư mục Stockflow đã khởi tạo đầy đủ.')
        if has_sample(target):
            return False
    target.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=target.parent, prefix='.stockflow-seed-') as tmp:
        root = Path(tmp)
        sample = root / 'sample'
        services = Services(root)
        try:
            services.start(sample, no_seed=True)
            timeline = populate(sample, services.base)
        finally:
            services.stop()
        date_sample(sample, timeline)
        import_rows(target if existing else sample, sample)
        if not existing:
            sample.rename(target)
    return True


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--data-dir', required=True, type=Path)
    args = parser.parse_args()
    try:
        added = seed(args.data_dir)
    except (ValueError, RuntimeError, OSError, sqlite3.Error) as exc:
        parser.exit(1, f'Không thể nạp bộ mẫu: {exc}\n')
    print('Đã thêm 50 sản phẩm, 10 danh mục, 10 nhà cung cấp, 10 phiếu nhập, 30 khách và 100 đơn.'
          if added else 'Kho đã có bộ mẫu. Không thêm bản ghi trùng.')
