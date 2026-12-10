#!/usr/bin/env python3
"""Export committed source, excluding local data; refuse suspicious tracked files."""
import argparse
import hashlib
import io
from pathlib import Path, PurePosixPath
import stat
import subprocess
import zipfile

ROOT = Path(__file__).resolve().parents[1]
NAME = 'multi-service-inventory-management-system'
PRIVATE_DIRS = {'data', 'backups', 'bin', 'obj', 'node_modules', '.git', '.venv', '__pycache__', 'keys', 'artifacts'}


def validate_members(archive):
    for item in archive.infolist():
        path = PurePosixPath(item.filename)
        parts = [part.lower() for part in path.parts]
        filename = parts[-1] if parts else ''
        mode = item.external_attr >> 16
        if (path.is_absolute() or '..' in parts or '\\' in item.filename or
            any(part in PRIVATE_DIRS for part in parts) or
            filename == 'demo-accounts.json' or filename.startswith('.env') or
            filename.endswith(('.db', '.db-wal', '.db-shm', '.sqlite', '.sqlite3', '.pem', '.key', '.pfx', '.p12', '.log')) or
            stat.S_ISLNK(mode)):
            raise ValueError('Refusing private/generated/unsafe path: ' + item.filename)


def package(root, output):
    def git(*args):
        return subprocess.check_output(['git', *args], cwd=root)
    if git('status', '--porcelain').strip():
        raise ValueError('Commit source changes first. The working tree must be clean, including untracked files.')
    commit = git('rev-parse', 'HEAD').decode().strip()
    prefix = f'{NAME}-{commit[:12]}'
    contents = git('archive', '--format=zip', f'--prefix={prefix}/', 'HEAD')
    with zipfile.ZipFile(io.BytesIO(contents)) as archive:
        validate_members(archive)
        if archive.testzip() is not None:
            raise ValueError('Archive integrity check failed.')
    output.mkdir(parents=True, exist_ok=True)
    destination = output/f'{prefix}.zip'
    checksum = output/f'{prefix}.zip.sha256'
    if destination.exists() or checksum.exists():
        raise ValueError('Archive or checksum already exists; choose a new output directory.')
    # Exclusive creation also refuses collisions occurring after the existence check.
    with destination.open('xb') as stream:
        stream.write(contents)
    with checksum.open('x') as stream:
        stream.write(hashlib.sha256(contents).hexdigest() + '  ' + destination.name + '\n')
    return destination, checksum


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, default=ROOT/'artifacts')
    args = parser.parse_args()
    try:
        archive, checksum = package(ROOT, args.output.resolve())
    except (OSError, ValueError, subprocess.CalledProcessError, zipfile.BadZipFile) as error:
        parser.exit(1, f'Packaging failed: {error}\n')
    print(f'Source archive: {archive}\nSHA-256: {checksum}')
    print('Contains committed source only; not a runtime binary or a database backup.')


if __name__ == '__main__':
    main()
