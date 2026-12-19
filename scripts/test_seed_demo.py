#!/usr/bin/env python3
"""Exercise the optional sample shop and transaction rollback on private databases."""
import json
import sqlite3
import tempfile
import unittest
from collections import Counter
from contextlib import closing
from pathlib import Path

from seed_demo import Client, DEMO, Services, database, has_sample, import_rows, seed


class SampleShopTest(unittest.TestCase):
    def test_sample(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            data = root / 'shop'
            self.assertTrue(seed(data))
            self.assertFalse(seed(data))
            services = Services(root)
            try:
                services.start(data)
                credentials = json.loads((data / 'demo-accounts.json').read_text())
                admin = Client(services.base, 'admin', credentials['Admin'])
                products = admin.call('/products')[1]
                self.assertEqual(len(products), 50)
                images = set()
                for p in products:
                    with admin.opener.open(services.base + '/products/' + p['id'] + '/image', timeout=5) as response:
                        image = response.read()
                    self.assertEqual(image, (DEMO / 'images' / (p['sku'] + '.jpg')).read_bytes())
                    images.add(image)
                self.assertEqual(len(images), 50)
                customers = admin.call('/customers')[1]
                self.assertEqual(len(customers), 30)
                self.assertTrue(all(c['orderCount'] > 0 for c in customers))
                orders = admin.call('/orders/period')[1]
                self.assertEqual(Counter(o['status'] for o in orders), {'Accepted': 80, 'Rejected': 12, 'Cancelled': 8})
                self.assertGreater(max(o['createdAt'] for o in orders) - min(o['createdAt'] for o in orders),
                                   27 * 86400000)
            finally:
                services.stop()

            with closing(sqlite3.connect(database(data, 'inventory'))) as db:
                self.assertEqual(db.execute('SELECT COUNT(DISTINCT SupplierId) FROM WarehouseDocuments').fetchone()[0], 10)
                self.assertEqual(db.execute('SELECT COUNT(DISTINCT CategoryId) FROM Products').fetchone()[0], 10)
                self.assertEqual(db.execute('''SELECT Sku FROM Products p WHERE Stock !=
                    (SELECT SUM(Delta) FROM StockMovements WHERE ProductId=p.Id)''').fetchall(), [])

            target = root / 'existing'
            try:
                services.start(target)
            finally:
                services.stop()
            def change_sku(old, new):
                with closing(sqlite3.connect(database(target, 'inventory'))) as db, db:
                    db.execute('UPDATE Products SET Sku=? WHERE Sku=?', (new, old))

            change_sku('KB-01', 'AUR-01')
            with self.assertRaises(sqlite3.IntegrityError):
                import_rows(target, data)
            self.assertFalse(has_sample(target))
            change_sku('AUR-01', 'KB-01')
            with closing(sqlite3.connect(database(target, 'orders'))) as db:
                self.assertEqual(db.execute('SELECT COUNT(*) FROM Orders').fetchone()[0], 0)
            import_rows(target, data)
            self.assertFalse(seed(target))
            with closing(sqlite3.connect(database(target, 'inventory'))) as db:
                self.assertEqual(db.execute('SELECT COUNT(*) FROM Products').fetchone()[0], 56)


if __name__ == '__main__':
    unittest.main()
