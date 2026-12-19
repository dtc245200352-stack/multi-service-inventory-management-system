#!/usr/bin/env python3
"""Run a repeatable local demo and recovery drill with a new, private dataset."""
import argparse
import contextlib
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import time
from http.cookiejar import CookieJar
from urllib.error import HTTPError, URLError
from urllib.request import Request, build_opener, HTTPCookieProcessor, urlopen
from backup import create, restore, verify

ROOT = Path(__file__).resolve().parents[1]


class Client:
    def __init__(self, base, username, password):
        self.base = base
        self.opener = build_opener(HTTPCookieProcessor(CookieJar()))
        self.csrf = self.call('/auth/csrf')[1]['token']
        status, _ = self.call('/auth/login', 'POST', {'username':username,'password':password})
        if status != 200:raise RuntimeError('Không đăng nhập được tài khoản diễn tập: ' + username)
        self.csrf = self.call('/auth/csrf')[1]['token']

    def call(self, path, method='GET', body=None, key=None):
        headers = {'Content-Type':'application/json'}
        if method != 'GET':headers['X-CSRF-TOKEN'] = self.csrf
        if key:headers['Idempotency-Key'] = key
        request = Request(self.base+path, data=None if body is None else json.dumps(body).encode(), method=method, headers=headers)
        try:
            with self.opener.open(request, timeout=15) as response:
                raw = response.read();return response.status, json.loads(raw) if raw else None
        except HTTPError as error:
            raw = error.read()
            try:value = json.loads(raw)
            except ValueError:value = None
            return error.code, value


class Services:
    def __init__(self, output):
        self.output = output;self.process = None;self.log = None
        with contextlib.ExitStack() as stack:
            ports = []
            for _ in range(3):
                sock = stack.enter_context(socket.socket());sock.bind(('127.0.0.1',0));ports.append(sock.getsockname()[1])
        self.ports = ports;self.base = f'http://localhost:{ports[0]}'

    def start(self, data, *, no_seed=False):
        p, g, h = self.ports
        self.log = (self.output/'services.log').open('a')
        self.process = subprocess.Popen([sys.executable,str(ROOT/'scripts/run.py'),'--data-dir',str(data),
            '--port',str(p),'--grpc-port',str(g),'--health-port',str(h), *(['--no-seed'] if no_seed else [])], cwd=ROOT, stdout=self.log, stderr=subprocess.STDOUT,
            env={**os.environ,'Logging__LogLevel__Default':'Warning','Logging__LogLevel__Microsoft.AspNetCore':'Warning'})
        deadline = time.monotonic()+35
        while time.monotonic()<deadline:
            if self.process.poll() is not None:break
            try:
                with urlopen(self.base+'/health/ready', timeout=2) as response:
                    if response.status == 200:return
            except (URLError, TimeoutError, ConnectionError):pass
            time.sleep(.2)
        raise RuntimeError('Dịch vụ chưa sẵn sàng; xem services.log trong thư mục diễn tập.')

    def stop(self):
        if self.process is not None:
            self.process.terminate()
            try:self.process.wait(timeout=20)
            except subprocess.TimeoutExpired:
                self.process.kill();self.process.wait()
            self.process = None
        if self.log is not None:self.log.close();self.log = None


def rehearse(output):
    # An exclusive new directory is required: never reset an existing rehearsal or demo.
    output = output.resolve()
    output.mkdir(mode=0o700, parents=True, exist_ok=False)
    started = time.monotonic();checks = [];services = Services(output)
    outcome = {'passed':False,'checks':checks,'kind':'automated-api-rehearsal'}

    def check(condition, message):
        if not condition:raise RuntimeError(message)
        checks.append({'name':message,'passed':True})
        print('ĐẠT: ' + message, flush=True)

    def stock(client, product_id):
        status, products = client.call('/products')
        if status != 200:raise RuntimeError('Không đọc được tồn kho.')
        return next(product['stock'] for product in products if product['id'] == product_id)

    def final_order(client, order):
        deadline = time.monotonic()+15
        while order['status'] == 'Pending' and time.monotonic()<deadline:
            time.sleep(.25)
            status, order = client.call('/orders/'+order['id'])
            if status != 200:raise RuntimeError('Không tra cứu được đơn diễn tập.')
        return order

    try:
        data = output/'data';services.start(data)
        secrets = json.loads((data/'demo-accounts.json').read_text())
        admin = Client(services.base, 'admin', secrets['Admin'])
        sales = Client(services.base, 'sales', secrets['Sales'])
        warehouse = Client(services.base, 'warehouse', secrets['Warehouse'])
        check(all(client.call('/auth/me')[0] == 200 for client in (admin,sales,warehouse)), 'Ba vai trò đăng nhập được; REST kết nối Inventory qua gRPC')
        status, product = admin.call('/products','POST',{'sku':'DEMO-BAO-VE','name':'Sản phẩm diễn tập','priceVnd':10000,'initialStock':5})
        check(status == 201 and product['stock'] == 5, 'Tạo sản phẩm tồn 5, giá 10.000 đồng')
        product_id = product['id'];path = '/products/'+product_id
        status, product = warehouse.call(path+'/stock','PATCH',{'delta':2,'version':product['version'],'reason':'Nhập hàng diễn tập'})
        check(status == 200 and product['stock'] == 7, 'Nhân viên kho nhập thêm 2, tồn bằng 7')
        body = {'customerName':'Khách diễn tập','items':[{'productId':product_id,'quantity':2}]}
        key = 'rehearsal-accepted-001'
        status, accepted = sales.call('/orders','POST',body,key)
        if status not in (201,202):raise RuntimeError('Không tạo được đơn diễn tập.')
        accepted = final_order(sales, accepted)
        check(accepted['status'] == 'Accepted' and accepted['totalVnd'] == 20000 and stock(admin,product_id) == 5, 'Đơn 2 sản phẩm được chấp nhận, tổng 20.000 đồng, tồn còn 5')
        status, repeated = sales.call('/orders','POST',body,key)
        check(status == 200 and repeated['id'] == accepted['id'] and stock(admin,product_id) == 5, 'Gửi lại cùng yêu cầu không tạo đơn hoặc trừ kho lần nữa')
        status, rejected = sales.call('/orders','POST',{'customerName':'Khách thiếu hàng','items':[{'productId':product_id,'quantity':6}]},'rehearsal-rejected-001')
        if status not in (201,202):raise RuntimeError('Không tạo được đơn thiếu hàng.')
        rejected = final_order(sales,rejected)
        check(rejected['status'] == 'Rejected' and stock(admin,product_id) == 5, 'Đơn 6 sản phẩm bị từ chối, tồn vẫn bằng 5')
        check(sales.call(path+'/stock','PATCH',{'delta':1,'version':product['version'],'reason':'Kiểm tra quyền'})[0] == 403 and
              warehouse.call('/orders','POST',body,'rehearsal-forbidden-001')[0] == 403, 'API chặn bán hàng sửa kho và nhân viên kho tạo đơn')
        status, events = admin.call('/orders/'+accepted['id']+'/events')
        status_moves, moves = admin.call(path+'/movements')
        check(status == 200 and [e['status'] for e in events] == ['Pending','Accepted'] and status_moves == 200 and
              sorted(m['delta'] for m in moves['items']) == [-2,2,5], 'Lịch sử đơn và nhập/trừ kho đúng với thao tác')
        services.stop()
        bundle = create(data, output/'backup')
        check(verify(bundle) == bundle, 'Gói sao lưu hai database vượt qua kiểm tra checksum và cấu trúc')
        restored = restore(bundle, output/'restored')
        services.start(restored)
        check(admin.call('/auth/me')[0] == 401, 'Phiên cũ không được dùng lại trên dữ liệu khôi phục')
        restored_admin = Client(services.base,'admin',secrets['Admin'])
        restored_sales = Client(services.base,'sales',secrets['Sales'])
        check(restored_admin.call('/orders/'+accepted['id'])[1]['status'] == 'Accepted' and
              restored_admin.call('/orders/'+rejected['id'])[1]['status'] == 'Rejected' and stock(restored_admin,product_id) == 5,
              'Khôi phục giữ nguyên hai đơn và tồn kho bằng 5')
        status, replay = restored_sales.call('/orders','POST',body,key)
        check(status == 200 and replay['id'] == accepted['id'] and stock(restored_admin,product_id) == 5,
              'Yêu cầu lặp sau khôi phục vẫn không trừ hàng thêm')
        outcome.update(passed=True,productId=product_id,acceptedOrderId=accepted['id'],rejectedOrderId=rejected['id'])
    except (OSError, ValueError, RuntimeError, KeyError, StopIteration) as error:
        outcome['error'] = str(error)
        print('CHƯA ĐẠT: '+str(error), file=sys.stderr)
    finally:
        services.stop()
        outcome['elapsedSeconds'] = round(time.monotonic()-started,2)
        result = output/'result.json';result.write_text(json.dumps(outcome,ensure_ascii=False,indent=2));os.chmod(result,0o600)
    print(f'Kết quả: {output / "result.json"}', flush=True)
    print('Dữ liệu và bản sao lưu được giữ riêng tư. Hai dịch vụ diễn tập đã dừng.', flush=True)
    return 0 if outcome['passed'] else 1


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, required=True, help='Thư mục MỚI để giữ dữ liệu, backup và kết quả diễn tập.')
    args = parser.parse_args()
    try:return rehearse(args.output)
    except (OSError, ValueError) as error:parser.exit(1, f'Không thể tạo buổi diễn tập: {error}\n')


if __name__ == '__main__':
    raise SystemExit(main())
