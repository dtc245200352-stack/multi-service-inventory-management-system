#!/usr/bin/env python3
"""Exercise startup failures without touching the user's demo data."""
import contextlib
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]


class RunnerChecks(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix='stockflow-runner-check-')
        self.addCleanup(self.temporary.cleanup)
        self.data = Path(self.temporary.name)/'data'
        with contextlib.ExitStack() as stack:
            self.ports = []
            for _ in range(3):
                sock = stack.enter_context(socket.socket())
                sock.bind(('127.0.0.1', 0)); self.ports.append(sock.getsockname()[1])

    def run_case(self, environment=None):
        p, g, h = self.ports
        return subprocess.run([sys.executable, str(ROOT/'scripts/run.py'), '--data-dir', str(self.data),
            '--port', str(p), '--grpc-port', str(g), '--health-port', str(h)],
            capture_output=True, text=True, timeout=10, env={**os.environ, **(environment or {})})

    def test_occupied_port_does_not_create_data(self):
        with socket.socket() as blocker:
            blocker.bind(('127.0.0.1', self.ports[0])); blocker.listen()
            result = self.run_case()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('unavailable', result.stderr)
        self.assertFalse(self.data.exists())

    def test_duplicate_ports_fail_before_data_creation(self):
        self.ports[1] = self.ports[0]
        result = self.run_case()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('three distinct ports', result.stderr)
        self.assertFalse(self.data.exists())

    def test_disabled_http2_has_actionable_error(self):
        result = self.run_case({'DOTNET_SYSTEM_NET_HTTP_SOCKETSHTTPHANDLER_HTTP2SUPPORT': 'false'})
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('HTTP/2 is disabled', result.stderr)
        self.assertFalse(self.data.exists())

    def test_corrupt_or_invalid_credentials_are_not_replaced(self):
        self.data.mkdir()
        file = self.data/'demo-accounts.json'
        values = ['not-json', '[]', '{}', json.dumps({'Admin':'short', 'Warehouse':'x'*12, 'Sales':'x'*12, 'InternalServiceKey':'x'*32})]
        for value in values:
            with self.subTest(value=value):
                file.write_text(value)
                result = self.run_case()
                self.assertNotEqual(result.returncode, 0)
                self.assertIn('Invalid demo-accounts.json', result.stderr)
                self.assertEqual(file.read_text(), value)
                self.assertFalse((self.data/'orders').exists())

    def test_missing_credentials_do_not_reset_existing_database(self):
        (self.data/'orders').mkdir(parents=True)
        database = self.data/'orders/orders.db'; database.write_bytes(b'existing-data')
        result = self.run_case()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('no credentials were replaced', result.stderr)
        self.assertEqual(database.read_bytes(), b'existing-data')
        self.assertFalse((self.data/'demo-accounts.json').exists())


if __name__ == '__main__':
    unittest.main(verbosity=2)
