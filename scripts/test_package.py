#!/usr/bin/env python3
"""Verify archive exclusion, commit consistency and no-overwrite behavior."""
import hashlib
from pathlib import Path
import subprocess
import tempfile
import unittest
import zipfile
from package_release import package, validate_members


class PackageChecks(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory(prefix='stockflow-package-check-')
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)/'repo'; self.root.mkdir()
        self.output = Path(temporary.name)/'output'
        self.git('init', '-q')
        self.git('config', 'user.name', 'Package Test')
        self.git('config', 'user.email', 'test@example.invalid')
        (self.root/'README.md').write_text('Source package test\n')
        (self.root/'.gitignore').write_text('data/\n')
        self.commit()

    def git(self, *args):
        return subprocess.check_output(['git', *args], cwd=self.root, stderr=subprocess.STDOUT)

    def commit(self):
        self.git('add', '.'); self.git('commit', '-qm', 'test fixture')

    def test_archive_excludes_ignored_data_and_matches_checksum(self):
        (self.root/'data').mkdir()
        (self.root/'data/demo-accounts.json').write_text('private fixture')
        archive, checksum = package(self.root, self.output)
        with zipfile.ZipFile(archive) as content:
            self.assertTrue(any(name.endswith('/README.md') for name in content.namelist()))
            self.assertFalse(any('/data/' in name for name in content.namelist()))
        self.assertEqual(hashlib.sha256(archive.read_bytes()).hexdigest(), checksum.read_text().split()[0])

    def test_dirty_source_is_rejected(self):
        (self.root/'README.md').write_text('uncommitted change')
        with self.assertRaisesRegex(ValueError, 'clean'):
            package(self.root, self.output)
        self.assertFalse(self.output.exists())

    def test_tracked_private_file_is_rejected(self):
        (self.root/'demo-accounts.json').write_text('test-only private fixture')
        self.commit()
        with self.assertRaisesRegex(ValueError, 'unsafe path'):
            package(self.root, self.output)
        self.assertFalse(self.output.exists())

    def test_container_secrets_are_rejected(self):
        for name in ('demo-accounts.txt', 'demo-accounts.txt.tmp', 'service.key', 'service.key.tmp'):
            with self.subTest(name=name):
                with tempfile.TemporaryDirectory() as tmp:
                    path = Path(tmp)/'contents.zip'
                    with zipfile.ZipFile(path, 'w') as archive:
                        archive.writestr('source/' + name, 'test fixture')
                    with zipfile.ZipFile(path) as archive, self.assertRaisesRegex(ValueError, 'unsafe path'):
                        validate_members(archive)

    def test_symlink_is_rejected(self):
        (self.root/'linked-file').symlink_to('README.md')
        self.commit()
        with self.assertRaisesRegex(ValueError, 'unsafe path'):
            package(self.root, self.output)

    def test_existing_archive_is_not_overwritten(self):
        archive, _ = package(self.root, self.output)
        before = archive.read_bytes()
        with self.assertRaisesRegex(ValueError, 'already exists'):
            package(self.root, self.output)
        self.assertEqual(archive.read_bytes(), before)


if __name__ == '__main__':
    unittest.main(verbosity=2)
