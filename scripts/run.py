#!/usr/bin/env python3
"""Run two independent services; Ctrl+C stops both. Build the solution first."""
import os, signal, subprocess, time, json, secrets, argparse, socket, shutil
from pathlib import Path
from urllib.request import urlopen
from urllib.error import URLError
ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--data-dir', type=Path, default=ROOT/'data')
parser.add_argument('--port', type=int, default=5180)
parser.add_argument('--grpc-port', type=int, default=5182)
parser.add_argument('--health-port', type=int, default=5181)
parser.add_argument('--no-seed', action='store_true', help='Do not seed sample products')
args = parser.parse_args()
if len({args.port,args.grpc_port,args.health_port}) != 3 or not all(1024 <= p <= 65535 for p in (args.port,args.grpc_port,args.health_port)):
    parser.error('Use three distinct ports between 1024 and 65535.')
# Fail before creating credentials or starting either service.
if not shutil.which('dotnet'):
    parser.error('dotnet was not found. Install .NET SDK 10 and build Stockflow.slnx first.')
for name in ('Inventory.Service', 'Orders.Service'):
    if not (ROOT/'src'/name/'bin/Debug/net10.0'/f'{name}.dll').is_file():
        parser.error('Build output is missing. Run dotnet build Stockflow.slnx first.')
if os.environ.get('DOTNET_SYSTEM_NET_HTTP_SOCKETSHTTPHANDLER_HTTP2SUPPORT', '').lower() in ('false','0'):
    parser.error('HTTP/2 is disabled in the environment. Unset DOTNET_SYSTEM_NET_HTTP_SOCKETSHTTPHANDLER_HTTP2SUPPORT before running gRPC.')
for port in (args.port,args.grpc_port,args.health_port):
    try:
        with socket.socket() as probe:
            # Match the local server's restart behavior while old connections are in TIME_WAIT.
            if os.name == 'posix':
                probe.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            probe.bind(('127.0.0.1',port))
            probe.listen(1)
    except OSError:
        parser.error(f'Local port {port} is unavailable. Stop the conflicting application or choose three different ports.')
data_root = args.data_dir.resolve()
processes = []
# Local bootstrap secrets are generated once; data/ is ignored by Git.
secret_file = data_root/'demo-accounts.json'
secret_file.parent.mkdir(parents=True, exist_ok=True)
if not secret_file.exists():
    if (data_root/'orders/orders.db').exists():
        raise SystemExit('Existing Order DB has no demo-accounts.json. Restore its original credentials file; no credentials were replaced.')
    credentials = {role: secrets.token_urlsafe(18) for role in ('Admin','Warehouse','Sales')}
    credentials['InternalServiceKey'] = secrets.token_urlsafe(36)
    with open(secret_file, 'x', opener=lambda path, flags: os.open(path, flags, 0o600)) as stream:
        json.dump(credentials, stream, indent=2)
else:
    try:
        credentials = json.loads(secret_file.read_text())
        if not isinstance(credentials, dict) or any(
            not isinstance(credentials.get(role), str) or not 12 <= len(credentials[role]) <= 128 or not credentials[role].strip()
            for role in ('Admin','Warehouse','Sales')):
            raise ValueError()
        key=credentials.get('InternalServiceKey')
        if not isinstance(key,str) or not 32 <= len(key) <= 256 or not key.strip():
            raise ValueError()
    except (OSError, ValueError):
        parser.error('Invalid demo-accounts.json. Restore the original private file; credentials were not replaced.')
secret_environment = {'InternalServiceKey': credentials['InternalServiceKey'],
    **{f'Auth__{role}Password': credentials[role] for role in ('Admin','Warehouse','Sales')}}
print(f'Local accounts: admin / warehouse / sales. Password file: {secret_file} (private; not committed).', flush=True)
def cleanup():
    for process in processes:
        if process.poll() is None: process.terminate()
    for process in processes:
        try: process.wait(timeout=8)
        except subprocess.TimeoutExpired: process.kill()
def stop(*_):
    cleanup()
    raise SystemExit(0)
signal.signal(signal.SIGINT, stop)
signal.signal(signal.SIGTERM, stop)
try:
    for name, settings in [
        ('Inventory.Service', {'DataDirectory':str(data_root/'inventory'), 'SeedDemo':str(not args.no_seed).lower(), 'GrpcPort':str(args.grpc_port), 'HealthPort':str(args.health_port)}),
        ('Orders.Service', {'DataDirectory':str(data_root/'orders'), 'InventoryUrl':f'http://localhost:{args.grpc_port}', 'Port':str(args.port)})]:
        project = ROOT/'src'/name
        dll = project/'bin/Debug/net10.0'/f'{name}.dll'
        if not dll.exists(): raise SystemExit('Run dotnet build Stockflow.slnx first.')
        processes.append(subprocess.Popen(['dotnet',str(dll)], cwd=project, env={**os.environ,**settings,**secret_environment}))
    print('Starting services; waiting for the REST → gRPC readiness check...', flush=True)
    deadline=time.monotonic()+30
    while time.monotonic()<deadline and all(p.poll() is None for p in processes):
        try:
            with urlopen(f'http://localhost:{args.port}/health/ready',timeout=2) as response:
                if response.status==200:break
        except (URLError, TimeoutError, ConnectionError):pass
        time.sleep(.2)
    else:
        raise SystemExit('Services did not become ready. Check the service errors above; both processes will be stopped.')
    print(f'\nStockflow ready: http://localhost:{args.port} — Ctrl+C to stop both services.\n', flush=True)
    while all(p.poll() is None for p in processes): time.sleep(.5)
    raise SystemExit(1)
finally:
    cleanup()
