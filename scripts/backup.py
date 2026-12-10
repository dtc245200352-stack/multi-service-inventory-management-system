#!/usr/bin/env python3
"""Create a coordinated two-database snapshot; restore only into a new directory."""
import argparse
import contextlib
import hashlib
import json
import os
from pathlib import Path
import shutil
import sqlite3
import tempfile
import time

DATABASES = ('orders/orders.db', 'inventory/inventory.db')
FILES = (*DATABASES, 'demo-accounts.json')


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def connect(path, mode='rw'):
    return sqlite3.connect(path.resolve().as_uri() + '?mode=' + mode, uri=True, timeout=5)


def validate_database(path, expected):
    with contextlib.closing(connect(path, 'ro')) as db:
        if db.execute('PRAGMA integrity_check').fetchone()[0] != 'ok':
            raise ValueError('Database integrity check failed: ' + expected)
        tables = {r[0] for r in db.execute("SELECT name FROM sqlite_master WHERE type='table'")}
        required = {'Orders','StaffUsers','StaffSessions'} if expected.startswith('orders/') else {'Products','Deductions','StockMovements'}
        if not required.issubset(tables):
            raise ValueError('Unexpected database schema: ' + expected)


def validate_credentials(path):
    values = json.loads(path.read_text())
    if not isinstance(values, dict) or any(
        not isinstance(values.get(k),str) or not low <= len(values[k]) <= high or not values[k].strip()
        for k,low,high in [('Admin',12,128),('Warehouse',12,128),('Sales',12,128),('InternalServiceKey',32,256)]):
        raise ValueError('Invalid credentials file')


def create(data_dir, output):
    data_dir, output = data_dir.resolve(), output.resolve()
    if output.exists() or output.is_relative_to(data_dir):
        raise ValueError('Output must be a new directory outside the source data directory.')
    for name in FILES:
        if not (data_dir/name).is_file():
            raise ValueError('Missing required source file: ' + name)
    validate_credentials(data_dir/'demo-accounts.json')
    output.parent.mkdir(parents=True, exist_ok=True)
    # Temporary bundle is private and only renamed into place after all checks pass.
    with tempfile.TemporaryDirectory(prefix='.stockflow-backup-', dir=output.parent) as temporary:
        stage = Path(temporary)/'bundle'; stage.mkdir(mode=0o700)
        with contextlib.ExitStack() as stack:
            # Hold both writers in a fixed order. Existing Pending + inventory receipt
            # is a valid recovery point; no completed order can escape this snapshot.
            for name in DATABASES:
                lock = stack.enter_context(contextlib.closing(connect(data_dir/name)))
                lock.execute('BEGIN IMMEDIATE')
            for name in DATABASES:
                target = stage/name; target.parent.mkdir(mode=0o700, exist_ok=True)
                with contextlib.closing(connect(data_dir/name, 'ro')) as source, contextlib.closing(sqlite3.connect(target)) as destination:
                    source.backup(destination)
                    destination.execute('PRAGMA journal_mode=DELETE')
                os.chmod(target, 0o600)
                validate_database(target, name)
            shutil.copyfile(data_dir/'demo-accounts.json', stage/'demo-accounts.json')
            os.chmod(stage/'demo-accounts.json',0o600)
        manifest = {'format':1,'createdAt':int(time.time()*1000),'files':{name:digest(stage/name) for name in FILES}}
        (stage/'manifest.json').write_text(json.dumps(manifest,indent=2))
        os.chmod(stage/'manifest.json',0o600)
        stage.rename(output)
    return output


def verify(backup):
    """Validate a private bundle without restoring or changing any files."""
    backup = backup.resolve()
    manifest = json.loads((backup/'manifest.json').read_text())
    if not isinstance(manifest, dict) or manifest.get('format') != 1 or not isinstance(manifest.get('files'), dict) or set(manifest['files']) != set(FILES):
        raise ValueError('Unsupported or incomplete backup manifest')
    for name in FILES:
        source = backup/name
        if not source.is_file() or source.is_symlink() or not source.resolve().is_relative_to(backup) or digest(source) != manifest['files'][name]:
            raise ValueError('Backup checksum or path validation failed: ' + name)
    for name in DATABASES:
        validate_database(backup/name, name)
    validate_credentials(backup/'demo-accounts.json')
    return backup


def restore(backup, destination):
    backup, destination = backup.resolve(), destination.resolve()
    if destination.exists():
        raise ValueError('Restore destination must not exist. Existing data will never be overwritten.')
    verify(backup)
    destination.parent.mkdir(parents=True,exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='.stockflow-restore-',dir=destination.parent) as temporary:
        stage=Path(temporary)/'data';stage.mkdir(mode=0o700)
        for name in FILES:
            target=stage/name;target.parent.mkdir(mode=0o700,exist_ok=True)
            shutil.copyfile(backup/name,target);os.chmod(target,0o600)
        # Restored data never resurrects previous login sessions. Data Protection keys
        # are intentionally omitted; the runner creates fresh keys on first start.
        with contextlib.closing(sqlite3.connect(stage/'orders/orders.db')) as db:
            db.execute('DELETE FROM StaffSessions');db.commit()
        stage.rename(destination)
    return destination


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    commands=parser.add_subparsers(dest='command',required=True)
    backup=commands.add_parser('create');backup.add_argument('--data-dir',type=Path,default=Path('data'));backup.add_argument('--output',type=Path,required=True)
    recover=commands.add_parser('restore');recover.add_argument('--backup',type=Path,required=True);recover.add_argument('--destination',type=Path,required=True)
    inspect=commands.add_parser('verify');inspect.add_argument('--backup',type=Path,required=True)
    args=parser.parse_args()
    try:
        if args.command=='create':result=create(args.data_dir,args.output)
        elif args.command=='verify':result=verify(args.backup)
        else:result=restore(args.backup,args.destination)
    except (ValueError,OSError,sqlite3.Error) as error:
        parser.exit(1,'Backup/restore failed: '+str(error)+'\n')
    print(f'{args.command.capitalize()} complete: {result}')
    print('Private bundle: contains account credentials and business data. Do not publish.')

if __name__=='__main__':main()
