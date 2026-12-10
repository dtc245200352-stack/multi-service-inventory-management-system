#!/usr/bin/env python3
"""Validate backups without touching application/demo data."""
import json
from pathlib import Path
import sqlite3
import tempfile
import unittest
from backup import create, restore, verify, digest


class BackupChecks(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory(prefix='stockflow-backup-check-')
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.source = self.root/'source'
        for service, tables in [('orders', ('Orders','StaffUsers','StaffSessions')), ('inventory', ('Products','Deductions','StockMovements'))]:
            directory = self.source/service; directory.mkdir(parents=True)
            with sqlite3.connect(directory/(service+'.db')) as db:
                for table in tables:
                    db.execute(f'CREATE TABLE {table}(Id TEXT PRIMARY KEY)')
                if service == 'orders':db.execute("INSERT INTO StaffSessions VALUES ('fixture-session')")
        self.credentials = {role:'Backup-Fixture-Password' for role in ('Admin','Warehouse','Sales')}
        self.credentials['InternalServiceKey'] = 'backup-fixture-service-key-with-enough-characters'
        (self.source/'demo-accounts.json').write_text(json.dumps(self.credentials))
        self.bundle = create(self.source, self.root/'bundle')

    def write_manifest(self, value):
        (self.bundle/'manifest.json').write_text(json.dumps(value))

    def update_digest(self, name):
        manifest = json.loads((self.bundle/'manifest.json').read_text())
        manifest['files'][name] = digest(self.bundle/name)
        self.write_manifest(manifest)

    def test_verify_changes_no_bundle_files(self):
        before = {str(p.relative_to(self.bundle)):digest(p) for p in self.bundle.rglob('*') if p.is_file()}
        self.assertEqual(verify(self.bundle), self.bundle)
        after = {str(p.relative_to(self.bundle)):digest(p) for p in self.bundle.rglob('*') if p.is_file()}
        self.assertEqual(before, after)
        with sqlite3.connect(self.bundle/'orders/orders.db') as db:
            self.assertEqual(db.execute('SELECT COUNT(*) FROM StaffSessions').fetchone()[0], 1)

    def test_restore_clears_only_restored_sessions(self):
        restored = restore(self.bundle, self.root/'restored')
        with sqlite3.connect(restored/'orders/orders.db') as db:
            self.assertEqual(db.execute('SELECT COUNT(*) FROM StaffSessions').fetchone()[0], 0)
        with sqlite3.connect(self.source/'orders/orders.db') as db:
            self.assertEqual(db.execute('SELECT COUNT(*) FROM StaffSessions').fetchone()[0], 1)

    def test_malformed_manifest_shapes_fail_cleanly(self):
        for value in [None, [], 'wrong', {'format':1,'files':None}, {'format':1,'files':[]}, {'format':2,'files':{}}]:
            with self.subTest(value=value):
                self.write_manifest(value)
                with self.assertRaises(ValueError):verify(self.bundle)

    def test_invalid_json_is_rejected(self):
        (self.bundle/'manifest.json').write_text('{invalid')
        with self.assertRaises(ValueError):verify(self.bundle)

    def test_corrupted_file_prevents_restore_creation(self):
        with (self.bundle/'inventory/inventory.db').open('ab') as file:file.write(b'changed')
        with self.assertRaisesRegex(ValueError, 'checksum'):restore(self.bundle, self.root/'restored')
        self.assertFalse((self.root/'restored').exists())

    def test_symlink_is_rejected_even_with_matching_bytes(self):
        original = self.bundle/'demo-accounts.json'
        target = self.root/'credentials-copy.json';target.write_bytes(original.read_bytes())
        original.unlink();original.symlink_to(target)
        with self.assertRaisesRegex(ValueError, 'path validation'):verify(self.bundle)

    def test_credentials_match_runner_constraints(self):
        for key, value in [('Admin',' '*12), ('Sales','x'*129), ('InternalServiceKey','x'*257)]:
            with self.subTest(key=key):
                (self.bundle/'demo-accounts.json').write_text(json.dumps({**self.credentials,key:value}))
                self.update_digest('demo-accounts.json')
                with self.assertRaisesRegex(ValueError, 'credentials'):verify(self.bundle)

    def test_existing_destination_is_never_overwritten(self):
        destination = self.root/'restored';destination.mkdir()
        sentinel = destination/'keep.txt';sentinel.write_text('keep')
        with self.assertRaisesRegex(ValueError, 'never be overwritten'):restore(self.bundle, destination)
        self.assertEqual(sentinel.read_text(), 'keep')


if __name__ == '__main__':
    unittest.main(verbosity=2)
