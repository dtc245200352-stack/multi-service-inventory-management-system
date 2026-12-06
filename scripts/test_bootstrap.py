#!/usr/bin/env python3
"""Verify the documented runner with brand-new data and after restart."""
import contextlib
import json
import os
from pathlib import Path
import socket
import subprocess
import tempfile
import time
from urllib.request import Request, build_opener, HTTPCookieProcessor
from http.cookiejar import CookieJar
from urllib.error import URLError

ROOT=Path(__file__).resolve().parents[1]
with tempfile.TemporaryDirectory(prefix='stockflow-bootstrap-') as temporary:
    data=Path(temporary)/'data'
    with contextlib.ExitStack() as reservations:
        ports=[]
        for _ in range(3):
            sock=reservations.enter_context(socket.socket());sock.bind(('127.0.0.1',0));ports.append(sock.getsockname()[1])
    base=f'http://localhost:{ports[0]}'
    command=['python3',str(ROOT/'scripts/run.py'),'--data-dir',str(data),'--port',str(ports[0]),'--grpc-port',str(ports[1]),'--health-port',str(ports[2])]
    original=None
    for run in range(2):
        log_path=Path(temporary)/f'run-{run}.log'
        with log_path.open('w') as log:
            process=subprocess.Popen(command,cwd=ROOT,stdout=log,stderr=subprocess.STDOUT)
            try:
                opener=build_opener(HTTPCookieProcessor(CookieJar()))
                deadline=time.monotonic()+30
                while time.monotonic()<deadline:
                    try:
                        with opener.open(base+'/health/ready',timeout=3) as response:
                            if response.status==200:break
                    except (URLError,TimeoutError):time.sleep(.2)
                else:raise AssertionError(log_path.read_text())
                credentials=json.loads((data/'demo-accounts.json').read_text())
                if original is not None:assert original==credentials,'Runner replaced existing credentials'
                original=credentials
                if os.name=='posix':assert (data/'demo-accounts.json').stat().st_mode&0o077==0,'Credentials are readable by other users'
                for name,role in [('admin','Admin'),('sales','Sales'),('warehouse','Warehouse')]:
                    opener=build_opener(HTTPCookieProcessor(CookieJar()))
                    with opener.open(base+'/auth/csrf') as response:token=json.load(response)['token']
                    request=Request(base+'/auth/login',data=json.dumps({'username':name,'password':credentials[role]}).encode(),headers={'Content-Type':'application/json','X-CSRF-TOKEN':token})
                    with opener.open(request) as response:assert json.load(response)['role']==role
                    with opener.open(base+'/products') as response:assert len(json.load(response))==6,'Demo seeding duplicated or missing'
                    with opener.open(base+'/dashboard') as response:assert json.load(response)['orders']['total']==0
                print('PASS: '+('fresh runner creates private credentials, 3 working roles, 6 products and 2 databases' if run==0 else 'runner restart preserves credentials and does not duplicate demo data'),flush=True)
            finally:
                process.terminate()
                try:process.wait(timeout=12)
                except subprocess.TimeoutExpired:process.kill();process.wait()
    assert (data/'orders/orders.db').is_file() and (data/'inventory/inventory.db').is_file()
print('ALL BOOTSTRAP CHECKS PASSED')
