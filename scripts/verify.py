#!/usr/bin/env python3
"""Build and verify the application with isolated temporary data."""
import argparse
from pathlib import Path
import shutil
import subprocess
import sys
import time

ROOT = Path(__file__).resolve().parents[1]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--no-restore', action='store_true', help='Use an already restored NuGet cache/project assets.')
    args = parser.parse_args()
    for tool in ('dotnet', 'node', 'git'):
        if not shutil.which(tool):
            parser.error(f'{tool} was not found in PATH. Install the prerequisites in README.md.')
    steps = []
    if not args.no_restore:
        steps.append(('Restore dependencies', ['dotnet', 'restore', 'Stockflow.slnx', '--disable-parallel', '--disable-build-servers', '-m:1']))
    steps.extend([
        ('Build services', ['dotnet', 'build', 'Stockflow.slnx', '--no-restore', '--disable-build-servers', '-m:1', '-p:UseSharedCompilation=false']),
        ('Check browser JavaScript syntax', ['node', '--check', 'src/Orders.Service/wwwroot/app.js']),
        ('Check workspace module', ['node', '--check', 'src/Orders.Service/wwwroot/workspace.js']),
        ('Check dashboard', ['node', '--check', 'src/Orders.Service/wwwroot/dashboard.js']),
        ('Verify catalog controls', ['node', 'scripts/test_interface.mjs']),
        ('Verify statistics and Excel', [sys.executable, 'scripts/test_statistics.py']),
        ('Verify persistent drafts', ['node', 'scripts/test_draft.mjs']),
        ('Verify source-package safety', [sys.executable, 'scripts/test_package.py']),
        ('Verify backup inspection and safe restore', [sys.executable, 'scripts/test_backup.py']),
        ('Verify startup validation', [sys.executable, 'scripts/test_runner.py']),
        ('Verify fresh startup and restart', [sys.executable, 'scripts/test_bootstrap.py']),
        ('Verify circuit transitions and concurrency', ['dotnet', 'tests/CircuitBreaker/bin/Debug/net10.0/CircuitBreaker.dll']),
        ('Verify independent service recovery', [sys.executable, 'scripts/test_services.py']),
        ('Verify traces, recovery, reconciliation and price changes', [sys.executable, 'scripts/test_operations.py']),
        ('Verify sample shop and rollback', [sys.executable, 'scripts/test_seed_demo.py']),
        ('Verify REST, gRPC, recovery and account security', [sys.executable, 'scripts/test_integration.py']),
    ])
    started = time.monotonic()
    for title, command in steps:
        print(f'\n>>> {title}', flush=True)
        result = subprocess.run(command, cwd=ROOT)
        if result.returncode:
            print(f'FAILED: {title}. Subsequent checks were not run.', file=sys.stderr)
            return 1
    print(f'\nALL VERIFICATION STEPS PASSED ({time.monotonic()-started:.1f}s). Local shop data was not used.', flush=True)
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
