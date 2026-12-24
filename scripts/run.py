#!/usr/bin/env python3
"""Run Stockflow locally. Use --service in separate terminals for independent restarts."""
import os, signal, subprocess, time, json, secrets, argparse, socket, shutil, tempfile
from pathlib import Path
from urllib.request import urlopen
from urllib.error import URLError

ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--service', choices=('both', 'orders', 'inventory'), default='both')
parser.add_argument('--data-dir', type=Path, default=ROOT/'data')
parser.add_argument('--port', type=int, default=5180)
parser.add_argument('--grpc-port', type=int, default=5182)
parser.add_argument('--health-port', type=int, default=5181)
parser.add_argument('--no-seed', action='store_true', help='Do not seed sample products')
args = parser.parse_args()
data_root = args.data_dir.resolve()
secret_file = data_root/'demo-accounts.json'
roles = ('Admin', 'Warehouse', 'Sales')

if len({args.port,args.grpc_port,args.health_port}) != 3 or not all(1024 <= p <= 65535 for p in (args.port,args.grpc_port,args.health_port)):
    parser.error('Use three distinct ports between 1024 and 65535.')
if not shutil.which('dotnet'):
    parser.error('dotnet was not found. Install .NET SDK 10 and build Stockflow.slnx first.')
if os.environ.get('DOTNET_SYSTEM_NET_HTTP_SOCKETSHTTPHANDLER_HTTP2SUPPORT', '').lower() in ('false','0'):
    parser.error('HTTP/2 is disabled in the environment. Unset DOTNET_SYSTEM_NET_HTTP_SOCKETSHTTPHANDLER_HTTP2SUPPORT before running gRPC.')

# Check only the binaries and sockets owned by the selected processes.
services = {}
ports = []
if args.service != 'orders':
    services['inventory'] = dict(DataDirectory=str(data_root/'inventory'), SeedDemo=str(not args.no_seed).lower(),
                                 GrpcPort=str(args.grpc_port), HealthPort=str(args.health_port))
    ports.extend((args.grpc_port, args.health_port))
if args.service != 'inventory':
    services['orders'] = dict(DataDirectory=str(data_root/'orders'), InventoryUrl=f'http://localhost:{args.grpc_port}', Port=str(args.port))
    ports.append(args.port)

def binary(service):
    name = service.capitalize()+'.Service'
    return ROOT/'src'/name/'bin/Debug/net10.0'/f'{name}.dll'

for service in services:
    if not binary(service).is_file():
        parser.error(f'Build output is missing for {service}. Run dotnet build Stockflow.slnx first.')
for port in ports:
    try:
        with socket.socket() as probe:
            if os.name == 'posix':
                probe.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            probe.bind(('127.0.0.1',port))
            probe.listen(1)
    except OSError:
        parser.error(f'Local port {port} is unavailable. Stop the conflicting application or choose another port.')

def credentials():
    secret_file.parent.mkdir(parents=True, exist_ok=True)
    if not secret_file.exists():
        if (data_root/'orders/orders.db').exists():
            raise SystemExit('Existing Order DB has no demo-accounts.json. Restore its original credentials file; no credentials were replaced.')
        # Both terminals may start together. Publish a complete private file once, never overwrite it.
        values = {role: secrets.token_urlsafe(18) for role in roles}
        values['InternalServiceKey'] = secrets.token_urlsafe(36)
        with tempfile.TemporaryDirectory(dir=data_root) as staging:
            temp = Path(staging)/secret_file.name
            with open(temp, 'x', opener=lambda path, flags: os.open(path, flags, 0o600)) as stream:
                json.dump(values, stream, indent=2)
            try:
                os.link(temp, secret_file)
            except FileExistsError:
                pass
    try:
        values = json.loads(secret_file.read_text())
        if not isinstance(values, dict) or any(
            not isinstance(values.get(role), str) or not 12 <= len(values[role]) <= 128 or not values[role].strip()
            for role in roles):
            raise ValueError()
        key = values.get('InternalServiceKey')
        if not isinstance(key,str) or not 32 <= len(key) <= 256 or not key.strip():
            raise ValueError()
        return values
    except (OSError, ValueError):
        parser.error('Invalid demo-accounts.json. Restore the original private file; credentials were not replaced.')

config = credentials()
if 'orders' in services:
    services['orders'].update({f'Auth__{role}Password': config[role] for role in roles})
    print(f'Local accounts: admin / warehouse / sales. Password file: {secret_file} (private; not committed).', flush=True)

processes = {}
def stop(*_):
    raise SystemExit(0)

signal.signal(signal.SIGINT, stop)
signal.signal(signal.SIGTERM, stop)
try:
    for service, settings in services.items():
        dll = binary(service)
        processes[service] = subprocess.Popen(['dotnet', str(dll)], cwd=ROOT/'src'/dll.stem,
            env={**os.environ, **settings, 'InternalServiceKey': config['InternalServiceKey']})
    # Individual processes need only their own liveness. Combined mode still verifies REST → gRPC.
    url = f'http://localhost:{args.health_port if args.service == "inventory" else args.port}'
    path = '/health/ready' if args.service == 'both' else '/health'
    print(f'Starting {args.service}; checking {url}{path} ...', flush=True)
    deadline = time.monotonic()+30
    while time.monotonic()<deadline and all(p.poll() is None for p in processes.values()):
        try:
            with urlopen(url+path,timeout=2) as response:
                if response.status==200:break
        except (URLError, TimeoutError, ConnectionError):pass
        time.sleep(.2)
    else:
        raise SystemExit('Startup check failed. Stopping only the processes started by this command.')
    label = {'both':'Stockflow ready', 'orders':'Orders running', 'inventory':'Inventory running (health)'}[args.service]
    print(f'{label}: {url} — Ctrl+C to stop {args.service}.', flush=True)
    while processes:
        for service, process in list(processes.items()):
            code = process.poll()
            if code is not None:
                del processes[service]
                print(f'{service} stopped (exit {code}). Other services are unaffected. Restart in another terminal with --service {service} and the same data and port options.', flush=True)
        if processes:
            time.sleep(.5)
    raise SystemExit(1)
finally:
    for process in processes.values():
        if process.poll() is None: process.terminate()
    for process in processes.values():
        try: process.wait(timeout=8)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()
