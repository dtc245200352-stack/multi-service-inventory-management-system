#!/usr/bin/env python3
"""Real REST -> gRPC -> independent SQLite integration tests. No external Python packages."""
import concurrent.futures, json, os, socket, sqlite3, subprocess, tempfile, time, uuid, copy, shutil
from pathlib import Path
from urllib.request import Request, urlopen, build_opener, HTTPCookieProcessor
from http.cookiejar import CookieJar
from urllib.error import HTTPError, URLError
from urllib.parse import urlencode
ROOT=Path(__file__).resolve().parents[1]
checks=0

def free_port():
    with socket.socket() as s:
        s.bind(('127.0.0.1',0));return s.getsockname()[1]

def check(condition,message):
    global checks
    assert condition,message
    checks+=1;print(f'PASS {checks:02d}: {message}',flush=True)

with tempfile.TemporaryDirectory(prefix='stockflow-test-') as temp:
    data=Path(temp);service_data=data;processes={};logs={}
    (data/'demo-accounts.json').write_text(json.dumps({**{role:'Test-Only-'+role+'-Password!2026' for role in ('Admin','Warehouse','Sales')},'InternalServiceKey':'test-service-key-only-in-temporary-tests-2026'}))
    port,grpc,health=free_port(),free_port(),free_port()
    base=f'http://localhost:{port}'
    clients={'anon':{'opener':build_opener(HTTPCookieProcessor(CookieJar())), 'csrf':''}}
    default_client='anon'
    def start(name):
        folder=ROOT/'src'/name
        env={**os.environ,'DataDirectory':str(service_data/('orders' if name=='Orders.Service' else 'inventory')),'Logging__LogLevel__Default':'Warning','Logging__LogLevel__Microsoft.AspNetCore':'Warning','InternalServiceKey':'test-service-key-only-in-temporary-tests-2026',**{f'Auth__{role}Password':'Test-Only-'+role+'-Password!2026' for role in ('Admin','Warehouse','Sales')}}
        if name=='Inventory.Service':env.update(GrpcPort=str(grpc),HealthPort=str(health),SeedDemo='true')
        else:env.update(Port=str(port),InventoryUrl=f'http://localhost:{grpc}')
        log=open(data/(name+'.log'),'a');logs[name]=log
        processes[name]=subprocess.Popen(['dotnet',str(folder/f'bin/Debug/net10.0/{name}.dll')],cwd=folder,env=env,stdout=log,stderr=subprocess.STDOUT)
    def stop(name):
        p=processes.pop(name,None)
        if p:
            p.terminate()
            try:p.wait(timeout=8)
            except subprocess.TimeoutExpired:p.kill();p.wait()
        if name in logs:logs.pop(name).close()
    def request(path,method='GET',body=None,key=None,origin=None,client=None,csrf=True,expected_user=None):
        account=clients[client or default_client]
        headers={'Content-Type':'application/json'}
        if csrf and method!='GET':headers['X-CSRF-TOKEN']=account['csrf']
        if key:headers['Idempotency-Key']=key
        if origin:headers['Origin']=origin
        if expected_user:headers['X-Stockflow-User']=expected_user
        req=Request(base+path,data=None if body is None else json.dumps(body).encode(),method=method,headers=headers)
        try:
            with account['opener'].open(req,timeout=15) as res:raw=res.read();return res.status,json.loads(raw) if raw else None
        except HTTPError as e:
            raw=e.read()
            try:value=json.loads(raw)
            except ValueError:value=raw.decode()
            return e.code,value
    def login(role,password=None,alias=None):
        name=alias or role.lower();clients[name]={'opener':build_opener(HTTPCookieProcessor(CookieJar())),'csrf':''}
        clients[name]['csrf']=request('/auth/csrf',client=name)[1]['token']
        status,user=request('/auth/login','POST',{'username':role.lower(),'password':password or 'Test-Only-'+role+'-Password!2026'},client=name)
        assert status==200,(status,user)
        clients[name]['csrf']=request('/auth/csrf',client=name)[1]['token']
        return user
    def wait_ready():
        deadline=time.monotonic()+30
        while time.monotonic()<deadline:
            try:
                if request('/health/ready')[0]==200:return
            except (URLError,TimeoutError,ConnectionError):pass
            time.sleep(.2)
        raise AssertionError('Services did not become ready')
    def products():return request('/products')[1]
    def stock(id):return next(p for p in products() if p['id']==id)['stock']
    def create_product(sku,quantity):
        status,p=request('/products','POST',{'sku':sku,'name':'Test '+sku,'priceVnd':10000,'initialStock':quantity})
        assert status==201,(status,p)
        return p
    def order(items,key=None,customer='Khách kiểm thử',client=None):
        return request('/orders','POST',{'customerName':customer,'items':[{'productId':id,'quantity':qty} for id,qty in items]},key or str(uuid.uuid4()),client=client)
    def terminal(id):
        deadline=time.monotonic()+20
        while time.monotonic()<deadline:
            result=request('/orders/'+id)[1]
            if result['status']!='Pending':return result
            time.sleep(.25)
        raise AssertionError('Pending order did not recover')
    try:
        start('Inventory.Service');start('Orders.Service');wait_ready()
        login('Admin');default_client='admin'
        check(len(products())==6,'Demo products available through real gRPC')
        p=create_product('TEST-A',10);q=create_product('TEST-B',0)
        key=str(uuid.uuid4());status,accepted=order([(p['id'],3)],key)
        accepted=terminal(accepted['id'])
        check(status in (201,202) and accepted['status']=='Accepted' and accepted['totalVnd']==30000 and stock(p['id'])==7,'Accepted order deducts stock and snapshots authoritative price')
        status,repeat=order([(p['id'],3)],key)
        check(status==200 and repeat['id']==accepted['id'] and stock(p['id'])==7,'Idempotent REST retry returns same order without another deduction')
        check(order([(p['id'],2)],key)[0]==409,'Same idempotency key with different contents is rejected')
        _,rejected=order([(p['id'],8)])
        check(terminal(rejected['id'])['status']=='Rejected' and stock(p['id'])==7,'Insufficient stock rejects order without stock change')
        _,multi=order([(p['id'],2),(q['id'],1)])
        check(terminal(multi['id'])['status']=='Rejected' and stock(p['id'])==7,'Multi-item deduction is all or nothing')
        check(order([(p['id'],0)])[0]==400 and order([(p['id'],-1)])[0]==400,'Zero and negative quantities rejected')
        check(order([(p['id'],1),(p['id'],1)])[0]==400,'Duplicate order lines rejected')
        check(request('/orders','POST',{'customerName':'Test','items':[{'productId':p['id'],'quantity':1}]})[0]==400,'Idempotency key required')
        check(request('/orders/'+str(uuid.uuid4()))[0]==404,'Unknown order returns 404')
        check(request('/products','POST',{'sku':'TEST-A','name':'Duplicate','priceVnd':1,'initialStock':0})[0]==409,'Duplicate SKU rejected')
        check(request('/products','POST',{'sku':'TEST-X','name':'Invalid','priceVnd':-1,'initialStock':1})[0]==400,'Negative product price rejected')
        current=next(x for x in products() if x['id']==p['id'])
        path='/products/'+p['id']+'/stock'
        body={'delta':5,'version':current['version'],'reason':'Nhập bổ sung'}
        status,updated=request(path,'PATCH',body)
        check(status==200 and updated['stock']==12,'Manual stock adjustment succeeds with current version')
        check(request(path,'PATCH',body)[0]==409 and stock(p['id'])==12,'Stale adjustment rejected to prevent lost updates')
        check(request(path,'PATCH',{'delta':-13,'version':updated['version'],'reason':'Invalid correction'})[0]==409,'Manual stock adjustment cannot make stock negative')
        check(request('/products','POST',{},origin='https://untrusted.example')[0]==403,'Cross-origin browser writes rejected')
        race=create_product('TEST-RACE',5)
        with concurrent.futures.ThreadPoolExecutor(max_workers=10) as pool:
            responses=list(pool.map(lambda _:order([(race['id'],1)]),range(12)))
        outcomes=[terminal(r[1]['id'])['status'] for r in responses]
        check(outcomes.count('Accepted')==5 and outcomes.count('Rejected')==7 and stock(race['id'])==0,'12 concurrent orders competing for 5 items accept exactly 5; no overselling')
        same=create_product('TEST-SAME',10);same_key=str(uuid.uuid4())
        with concurrent.futures.ThreadPoolExecutor(max_workers=6) as pool:
            responses=list(pool.map(lambda _:order([(same['id'],2)],same_key),range(6)))
        ids={r[1]['id'] for r in responses};terminal(next(iter(ids)))
        check(len(ids)==1 and stock(same['id'])==8,'6 concurrent retries of the same request create one order and one deduction')
        # Simulate crash boundary: inventory committed, order status write not persisted.
        stop('Orders.Service')
        orders_db=data/'orders/orders.db';inventory_db=data/'inventory/inventory.db'
        with sqlite3.connect(orders_db) as db:
            db.execute("UPDATE Orders SET Status='Pending',NextAttemptAt=0,ResultJson='[]' WHERE Id=?",(accepted['id'],))
        start('Orders.Service');wait_ready();recovered=terminal(accepted['id'])
        check(recovered['status']=='Accepted' and stock(p['id'])==12,'Recovery after inventory commit reuses receipt, without double deduction')
        offline=create_product('TEST-OFFLINE',4)
        stop('Inventory.Service')
        status,pending=order([(offline['id'],2)])
        check(status==202 and pending['status']=='Pending','Inventory outage preserves order as Pending instead of false rejection')
        start('Inventory.Service');wait_ready();recovered=terminal(pending['id'])
        check(recovered['status']=='Accepted' and stock(offline['id'])==2,'Pending order automatically completes after Inventory restarts')
        stop('Orders.Service');stop('Inventory.Service');start('Inventory.Service');start('Orders.Service');wait_ready()
        check(request('/orders/'+pending['id'])[1]['status']=='Accepted' and stock(offline['id'])==2,'Orders and inventory persist across both service restarts')
        with sqlite3.connect(inventory_db) as db:
            inventory_tables={r[0] for r in db.execute("SELECT name FROM sqlite_master WHERE type='table'")}
            receipts=db.execute('SELECT COUNT(*) FROM Deductions WHERE OrderId=?',(pending['id'],)).fetchone()[0]
            movements=db.execute('SELECT COUNT(*) FROM StockMovements WHERE OrderId=?',(pending['id'],)).fetchone()[0]
        with sqlite3.connect(orders_db) as db:order_tables={r[0] for r in db.execute("SELECT name FROM sqlite_master WHERE type='table'")}
        check(receipts==1 and movements==1,'Recovered order has exactly one inventory receipt and one stock movement')
        check('Orders' not in inventory_tables and 'Products' not in order_tables and 'Orders' in order_tables and 'Products' in inventory_tables,'Order DB and Inventory DB physically separate with no shared business tables')
        # Search must query the database, not just filter the original last-100 response.
        customer='Nhóm tra cứu %_Ánh'
        with concurrent.futures.ThreadPoolExecutor(max_workers=6) as pool:
            extra=list(pool.map(lambda _:order([(q['id'],1)],customer=customer),range(105)))
        extra_ids={r[1]['id'] for r in extra}
        for id in extra_ids:terminal(id)
        def search(**values):return request('/orders/search?'+urlencode(values))
        status,page1=search(q='nhóm TRA CỨU %_ánh',status='Rejected',page=1,pageSize=10)
        page2=search(q=customer,status='Rejected',page=2,pageSize=10)[1]
        check(status==200 and page1['total']==105 and len(page1['items'])==10,'Unicode case-insensitive literal search finds all 105 matching orders, including beyond legacy 100 limit')
        check(not({o['id'] for o in page1['items']}&{o['id'] for o in page2['items']}),'Adjacent order pages have no duplicates with deterministic ordering')
        last=search(q=customer,page=11,pageSize=10)[1]
        check(len(last['items'])==5 and last['total']==105 and last['totalAll']>105,'Last page and filtered versus overall totals are correct')
        oldest=search(q=customer,status='Rejected',sort='oldest',pageSize=5)[1]['items']
        check([o['id'] for o in oldest]==[o['id'] for o in reversed(last['items'])],'Sorting by oldest applies before pagination with stable tie breaking')
        check(search(sort='unknown')[0]==400,'Unsupported order sorting is rejected')
        check(search(q=customer,status='Accepted')[1]['total']==0,'Customer and status filters combine correctly')
        by_id=search(q=accepted['id'])[1]
        check(by_id['total']==1 and by_id['items'][0]['id']==accepted['id'],'Search can retrieve an older order by full ID')
        check(search(q="' OR 1=1 --")[1]['total']==0 and search(q='%_')[1]['total']==105,'Search treats SQL-like and wildcard text literally')
        check(search(q=customer,page=999)[1]['items']==[],'Out-of-range page returns empty items while preserving total')
        check(all(search(**v)[0]==400 for v in [{'page':0},{'page':-1},{'pageSize':101},{'status':'Deleted'},{'q':'x'*101}]),'Invalid order filters and page bounds return 400')
        history_path='/products/'+p['id']+'/movements'
        status,history=request(history_path)
        check(status==200 and history['total']==3 and sorted(m['delta'] for m in history['items'])==[-3,5,10],'Inventory history exposes initial stock, deduction and manual adjustment exactly once')
        check(any(m['orderId']==accepted['id'] and m['delta']==-3 for m in history['items']) and any(m['reason']=='Nhập bổ sung' for m in history['items']),'Stock history preserves order reference and manual adjustment reason')
        h1=request(history_path+'?page=1&pageSize=1')[1];h2=request(history_path+'?page=2&pageSize=1')[1]
        check(h1['total']==3 and len(h1['items'])==1 and h1['items'][0]['id']!=h2['items'][0]['id'],'Stock history pagination returns distinct rows and full total')
        check(request('/products/'+q['id']+'/movements')[1]['total']==1,'Rejected orders do not create stock movements')
        check(request('/products/'+str(uuid.uuid4())+'/movements')[0]==404 and request(history_path+'?page=0')[0]==400 and request(history_path+'?pageSize=101')[0]==400,'Inventory validates history product ID and paging through gRPC')
        check(request('/products',client='anon')[0]==401 and request('/orders/search',client='anon')[0]==401,'Anonymous callers cannot read business APIs')
        check(request('/products','POST',{},csrf=False)[0]==400,'Authenticated writes require a valid CSRF token')
        admin=request('/auth/me')[1];sales=login('Sales');warehouse=login('Warehouse')
        check(admin['role']=='Admin' and sales['role']=='Sales' and warehouse['role']=='Warehouse','Login assigns persisted server-side roles')
        check(request('/dashboard',expected_user=admin['id'])[0]==200 and request('/dashboard',expected_user=sales['id'])[0]==401 and
              request('/products','POST',{},expected_user=sales['id'])[0]==401,'A stale browser tab cannot read or write using a different staff session')
        restricted=[('/staff','GET'),('/services','GET'),('/settings','PATCH'),('/activity','GET'),('/staff/'+admin['id'],'PATCH')]
        check(all(request(path,method,{} if method!='GET' else None,client=role)[0]==403
                  for role in ('warehouse','sales') for path,method in restricted),'Both non-admin roles are denied staff, audit, service and settings operations')
        check(all(request(path,method,{},client='sales')[0]==403 for path,method in
                  [('/directory','POST'),('/directory/'+str(uuid.uuid4()),'PATCH'),('/warehouse/documents','POST')]),
              'Sales cannot change categories, suppliers or warehouse documents')
        check(all(request(path,method,None if method=='GET' else {},client='warehouse')[0]==403 for path,method in
                  [('/customers','POST'),('/customers/'+str(uuid.uuid4()),'PATCH'),('/customers/'+str(uuid.uuid4())+'/orders','GET')]),
              'Warehouse cannot modify customer records or access customer histories')
        week=create_product('WEEK-ONE',12)
        product_path='/products/'+week['id']
        edit={'name':'Tên mới tuần một','priceVnd':20000,'isActive':True,'version':week['version']}
        check(request('/products','POST',{'sku':'FORGED','name':'Unauthorized','priceVnd':1,'initialStock':0},client='sales')[0]==403 and request(product_path,'PATCH',edit,client='sales')[0]==403,'Sales cannot create or edit the catalog via direct API')
        adjust={'delta':1,'version':week['version'],'reason':'Kiểm thử quyền kho'}
        check(request(product_path+'/stock','PATCH',adjust,client='sales')[0]==403,'Sales cannot bypass stock permissions with direct HTTP calls')
        status,changed=request(product_path+'/stock','PATCH',adjust,client='warehouse')
        check(status==200 and changed['stock']==13,'Warehouse can adjust stock')
        check(order([(week['id'],1)],client='warehouse')[0]==403,'Warehouse cannot create orders')
        sale_key=str(uuid.uuid4());_,old_order=order([(week['id'],1)],sale_key,client='sales');old_order=terminal(old_order['id'])
        check(old_order['status']=='Accepted' and old_order['totalVnd']==10000,'Sales can create an order with authoritative price')
        live=next(x for x in products() if x['id']==week['id']);edit['version']=live['version']
        status,edited=request(product_path,'PATCH',edit)
        check(status==200 and edited['name']==edit['name'] and edited['priceVnd']==20000 and edited['stock']==12,'Admin edits product metadata without changing stock')
        check(request(product_path,'PATCH',edit)[0]==409,'Stale metadata update cannot overwrite newer product version')
        edit.update(version=edited['version'],isActive=False)
        status,inactive=request(product_path,'PATCH',edit)
        _,inactive_order=order([(week['id'],1)],client='sales')
        check(status==200 and not inactive['isActive'] and terminal(inactive_order['id'])['status']=='Rejected' and stock(week['id'])==12,'Inactive products reject new orders without deducting stock')
        _,replayed=order([(week['id'],1)],sale_key,client='sales')
        check(replayed['id']==old_order['id'] and replayed['lines'][0]['name']=='Test WEEK-ONE' and replayed['totalVnd']==10000 and stock(week['id'])==12,'Existing order preserves original name and price after edit/deactivation and retry')
        edit.update(version=inactive['version'],isActive=True)
        status,active=request(product_path,'PATCH',edit)
        check(status==200 and active['isActive'],'Admin can reactivate product without deleting its history')
        _,separate_key=order([(week['id'],1)],sale_key,client='admin')
        check(separate_key['id']!=old_order['id'],'Idempotency keys are isolated between staff accounts')
        jar=next(h.cookiejar for h in clients['sales']['opener'].handlers if isinstance(h,HTTPCookieProcessor))
        replay_jar=CookieJar()
        for cookie in jar:replay_jar.set_cookie(copy.copy(cookie))
        clients['replay']={'opener':build_opener(HTTPCookieProcessor(replay_jar)),'csrf':clients['sales']['csrf']}
        check(request('/auth/logout','POST',{},client='sales')[0]==200 and request('/auth/me',client='sales')[0]==401,'Logout revokes the session and prevents subsequent API access')
        # Database proof: passwords are salted hashes, never plaintext.
        with sqlite3.connect(orders_db) as db:
            hashes=db.execute('SELECT PasswordHash FROM StaffUsers').fetchall()
            db.execute("UPDATE StaffSessions SET ExpiresAt=0 WHERE UserId=?",(warehouse['id'],))
        check(len(hashes)==3 and all('Password!2026' not in h[0] and h[0].startswith('AQAAAA') for h in hashes),'Only ASP.NET Identity password hashes are persisted')
        check(request('/auth/me',client='warehouse')[0]==401,'Expired server-side session is rejected')
        clients['anon']['csrf']=request('/auth/csrf',client='anon')[1]['token']
        for _ in range(6):
            status,error=request('/auth/login','POST',{'username':'sales','password':'wrong-password'},client='anon')
            assert status==401 and error['title']=='Tên đăng nhập hoặc mật khẩu không đúng.'
        check(request('/auth/me',client='anon')[0]==401,'Incorrect login attempts never issue a session')
        login('Sales')
        check(request('/auth/me',client='sales')[0]==200,'Correct password works immediately after repeated failed logins')
        check(request('/auth/me',client='replay')[0]==401,'Copied authentication cookie cannot be replayed after logout')
        result=subprocess.run(['dotnet',str(ROOT/'tests/GrpcBoundary/bin/Debug/net10.0/GrpcBoundary.dll'),f'http://localhost:{grpc}'],env={**os.environ,'InternalServiceKey':'test-service-key-only-in-temporary-tests-2026'},capture_output=True,text=True,timeout=15)
        check(result.returncode==0,'Direct gRPC requires service credentials: '+result.stdout.strip()+result.stderr[-300:])
        # Recreate the previous Products schema on test-only data, preserving rows.
        stop('Inventory.Service')
        with sqlite3.connect(inventory_db) as db:
            expected=db.execute('SELECT COUNT(*),SUM(Stock) FROM Products').fetchone()
            db.execute('ALTER TABLE Products DROP COLUMN IsActive');db.execute('PRAGMA user_version=1')
        start('Inventory.Service');wait_ready()
        migrated=products()
        check(len(migrated)==expected[0] and sum(x['stock'] for x in migrated)==expected[1] and all(x['isActive'] for x in migrated),'Legacy inventory schema upgrades without losing products or stock')
        # Week two: auditable identities, summaries, graceful outage and full restore.
        warehouse=login('Warehouse')
        trace=create_product('WEEK-TWO',7)
        trace_path='/products/'+trace['id']
        before=request(trace_path+'/events')[1]
        check(before['total']==1 and before['items'][0]['actorName']=='admin' and before['items'][0]['after']['stock']==7 and before['items'][0]['before'] is None,'Product creation audit stores server actor and initial snapshot')
        forged={'delta':2,'version':trace['version'],'reason':'Forged actor','actorName':'admin'}
        check(request(trace_path+'/stock','PATCH',forged,client='warehouse')[0]==400 and stock(trace['id'])==7,'Client cannot forge actor fields in stock adjustment')
        adjust={'delta':2,'version':trace['version'],'reason':'Nhập kiểm thử tuần hai'}
        status,adjusted=request(trace_path+'/stock','PATCH',adjust,client='warehouse')
        moves=request(trace_path+'/movements')[1]['items']
        check(status==200 and any(m['actorId']==warehouse['id'] and m['actorName']=='warehouse' and m['delta']==2 for m in moves),'Stock movement carries authenticated warehouse identity through gRPC')
        check(request(trace_path+'/stock','PATCH',adjust,client='warehouse')[0]==409 and stock(trace['id'])==9 and request(trace_path+'/events')[1]['total']==2,'Retry of uncertain adjustment with original version cannot double-add stock or audit rows')
        status,edited=request(trace_path,'PATCH',{'name':'Tên mới tuần hai','priceVnd':25000,'isActive':False,'version':adjusted['version']})
        events=request(trace_path+'/events')[1]
        change=next(e for e in events['items'] if e['action']=='Updated')
        check(status==200 and change['before']['priceVnd']==10000 and change['after']['priceVnd']==25000 and not change['after']['isActive'] and change['actorId']==admin['id'],'Catalog audit records exact before/after values and authenticated admin')
        e1=request(trace_path+'/events?pageSize=1&page=1')[1];e2=request(trace_path+'/events?pageSize=1&page=2')[1]
        check(events['total']==3 and e1['items'][0]['id']!=e2['items'][0]['id'] and request(trace_path+'/events?page=0')[0]==400 and request('/products/'+str(uuid.uuid4())+'/events')[0]==404,'Audit pagination has distinct pages and validates product/page')
        check(request('/dashboard',client='anon')[0]==401 and request(trace_path+'/events',client='anon')[0]==401 and request('/orders/'+old_order['id']+'/events',client='anon')[0]==401,'Statistics and both audit endpoints require login')
        summary=request('/dashboard')[1];catalog=products();inv=summary['inventory']
        recent=summary['orders']['recent']
        check(len(recent)==10 and all(set(row)=={'id','status','updatedAt'} for row in recent)
              and len({row['id'] for row in recent})==10 and recent==sorted(recent,key=lambda x:(x['updatedAt'],x['id']),reverse=True),
              'Notifications contain the ten most recent order states without customer data')
        check(summary['inventoryAvailable'] and inv['products']==len(catalog) and inv['stockUnits']==sum(x['stock'] for x in catalog) and inv['activeProducts']==sum(x['isActive'] for x in catalog),'Inventory summary matches database-backed catalog totals including inactive stock')
        check(inv['lowStock']==sum(x['isActive'] and 1<=x['stock']<=10 for x in catalog) and inv['outOfStock']==sum(x['isActive'] and x['stock']==0 for x in catalog) and all(x['isActive'] and x['stock']<=10 for x in inv['attention']),'Low-stock summary excludes inactive products and shows only eligible attention items')
        with sqlite3.connect(orders_db) as db:
            states=dict(db.execute('SELECT Status,COUNT(*) FROM Orders GROUP BY Status'))
        check(summary['orders']['total']==sum(states.values()) and all(summary['orders'][k.lower()]==states.get(k,0) for k in ('Pending','Accepted','Rejected')),'Order summary counts all orders and states beyond list pagination')
        check(request('/dashboard',client='sales')[0]==200 and request('/dashboard',client='warehouse')[0]==200,'All staff roles can read operational summaries')
        offline2=create_product('WEEK-TWO-OFFLINE',4)
        stop('Inventory.Service')
        recovery_key=str(uuid.uuid4());status,pending2=order([(offline2['id'],2)],recovery_key,client='sales')
        degraded=request('/dashboard')[1]
        check(any(o['id']==pending2['id'] and o['status']=='Pending' for o in degraded['orders']['recent']),
              'Pending orders remain visible in notifications when inventory is offline')
        check(status==202 and pending2['createdByName']=='sales' and pending2['nextAttemptAt']>0 and request('/orders/'+pending2['id'])[0]==200 and not degraded['inventoryAvailable'] and degraded['inventory'] is None and degraded['orders']['pending']>=1,'During inventory outage orders remain readable and summaries explicitly report unavailable stock')
        # Snapshot while Pending, before inventory recovers. Both DBs must be restored together.
        bundle=data/'bundle'
        operation=subprocess.run(['python3',str(ROOT/'scripts/backup.py'),'create','--data-dir',str(data),'--output',str(data.parent/(data.name+'-bundle'))],capture_output=True,text=True,timeout=25)
        external_bundle=data.parent/(data.name+'-bundle')
        assert operation.returncode==0,operation.stdout+operation.stderr
        shutil.move(external_bundle,bundle)
        check((bundle/'manifest.json').exists() and len(json.loads((bundle/'manifest.json').read_text())['files'])==3,'Backup creates coordinated two-DB snapshot and private credentials manifest')
        start('Inventory.Service');wait_ready();done=terminal(pending2['id'])
        moves=request('/products/'+offline2['id']+'/movements')[1]['items']
        check(done['status']=='Accepted' and done['createdByName']=='sales' and stock(offline2['id'])==2 and any(m['orderId']==done['id'] and m['actorName']=='sales' for m in moves),'Recovery retains original sales actor in stock deduction, not the background worker')
        timeline=request('/orders/'+done['id']+'/events')[1]
        check([e['status'] for e in timeline]==['Pending','Accepted'] and timeline[0]['actorName']=='sales','Order timeline has one create and one terminal transition despite recovery')
        order([(offline2['id'],2)],recovery_key,client='sales')
        check(len(request('/orders/'+done['id']+'/events')[1])==2,'Replaying a completed order does not duplicate its timeline')
        restored=data/'restored'
        operation=subprocess.run(['python3',str(ROOT/'scripts/backup.py'),'restore','--backup',str(bundle),'--destination',str(restored)],capture_output=True,text=True,timeout=25)
        assert operation.returncode==0,operation.stdout+operation.stderr
        with sqlite3.connect(restored/'orders/orders.db') as db:
            pending_status=db.execute('SELECT Status FROM Orders WHERE Id=?',(pending2['id'],)).fetchone()[0]
            sessions=db.execute('SELECT COUNT(*) FROM StaffSessions').fetchone()[0]
        check(pending_status=='Pending' and sessions==0 and (restored/'demo-accounts.json').exists(),'Restore preserves snapshot point and credentials while invalidating all previous sessions')
        check(subprocess.run(['python3',str(ROOT/'scripts/backup.py'),'restore','--backup',str(bundle),'--destination',str(restored)],capture_output=True,timeout=15).returncode!=0,'Restore refuses existing destination instead of overwriting data')
        corrupt=data/'corrupt';shutil.copytree(bundle,corrupt)
        with open(corrupt/'inventory/inventory.db','ab') as stream:stream.write(b'corrupted')
        check(subprocess.run(['python3',str(ROOT/'scripts/backup.py'),'restore','--backup',str(corrupt),'--destination',str(data/'bad-restore')],capture_output=True,timeout=15).returncode!=0 and not (data/'bad-restore').exists(),'Checksum failure rejects damaged backup before creating restored data')
        stop('Orders.Service');stop('Inventory.Service');service_data=restored
        start('Inventory.Service');start('Orders.Service');wait_ready()
        check(request('/auth/me')[0]==401,'Old browser session is unusable after restore')
        login('Admin');login('Sales');restored_order=terminal(pending2['id'])
        check(restored_order['status']=='Accepted' and stock(offline2['id'])==2 and request(trace_path+'/events')[1]['total']==3,'Restored services complete saved Pending once and retain audit history')
        _,restored_retry=order([(offline2['id'],2)],recovery_key,client='sales')
        check(restored_retry['id']==pending2['id'] and stock(offline2['id'])==2,'Idempotency continues working after full two-service restore')
        # Password lifecycle uses only temporary accounts/databases, never demo credentials.
        old_password='Test-Only-Sales-Password!2026'
        new_password='Changed-Sales-Password!2026'
        change={'currentPassword':old_password,'newPassword':new_password}
        check(request('/auth/password','POST',change,client='anon')[0]==401,'Anonymous callers cannot change a password')
        check(request('/auth/password','POST',change,client='sales',csrf=False)[0]==400,'Password changes require CSRF protection')
        invalid=[None,'short',' '*12,'x'*129,old_password]
        check(all(request('/auth/password','POST',{'currentPassword':old_password,'newPassword':v},client='sales')[0]==400 for v in invalid),'Password changes reject missing, short, whitespace, oversized and unchanged passwords')
        check(request('/auth/password','POST',{**change,'userId':admin['id']},client='sales')[0]==400,'Password target is derived from the session; forged userId is rejected')
        check(request('/auth/password','POST',{**change,'currentPassword':'incorrect'},client='sales')[0]==400 and request('/auth/me',client='sales')[0]==200,'Incorrect current password does not revoke a valid session or change credentials')
        login('Sales',alias='sales-second')
        status,_=request('/auth/password','POST',change,client='sales')
        check(status==200 and request('/auth/me',client='sales')[0]==401 and request('/auth/me',client='sales-second')[0]==401,'Successful change signs out the current session and a separate session of the same user')
        check(request('/auth/me',client='admin')[0]==200,'Password change leaves other accounts signed in')
        clients['anon']['csrf']=request('/auth/csrf',client='anon')[1]['token']
        check(request('/auth/login','POST',{'username':'sales','password':old_password},client='anon')[0]==401,'Old password no longer authenticates')
        login('Sales',new_password)
        check(request('/auth/me',client='sales')[1]['role']=='Sales','New password authenticates with the original role')
        with sqlite3.connect(service_data/'orders/orders.db') as db:
            stored=db.execute("SELECT PasswordHash FROM StaffUsers WHERE Username='sales'").fetchone()[0]
        check(stored.startswith('AQAAAA') and new_password not in stored,'New password is persisted only as an Identity hash')
        stop('Orders.Service');start('Orders.Service');wait_ready();login('Sales',new_password)
        check(request('/auth/me',client='sales')[0]==200,'Restart preserves the changed password instead of reapplying bootstrap credentials')
        login('Warehouse')
        warehouse_change={'currentPassword':'wrong-current','newPassword':'Changed-Warehouse-Password!2026'}
        for _ in range(6):
            status,error=request('/auth/password','POST',warehouse_change,client='warehouse')
            assert status==400 and error['title']=='Mật khẩu hiện tại không đúng hoặc phiên đăng nhập không còn hợp lệ.'
        check(request('/auth/me',client='warehouse')[0]==200,'Incorrect current passwords leave the active session intact')
        warehouse_change['currentPassword']='Test-Only-Warehouse-Password!2026'
        login('Warehouse',alias='warehouse-second')
        check(request('/auth/me',client='warehouse-second')[0]==200,'Password-change failures do not block sign-in')
        check(request('/auth/password','POST',warehouse_change,client='warehouse')[0]==200,'Correct current password allows an immediate password change')
        login('Warehouse',warehouse_change['newPassword'])
        login('Sales',new_password,alias='sales-race')
        competing=[('sales','Concurrent-Sales-Password-A!2026'),('sales-race','Concurrent-Sales-Password-B!2026')]
        def change_concurrently(item):
            client,password=item
            return request('/auth/password','POST',{'currentPassword':new_password,'newPassword':password},client=client)[0]
        with concurrent.futures.ThreadPoolExecutor(max_workers=2) as pool:
            outcomes=list(pool.map(change_concurrently,competing))
        check(outcomes.count(200)==1 and all(code in (200,400,401) for code in outcomes),'Concurrent password changes succeed exactly once; revoked sessions cannot overwrite the winner')
        winner=competing[outcomes.index(200)][1];login('Sales',winner)
        check(request('/auth/me',client='sales')[0]==200,'Winning concurrent password is usable')
        admin_change={'currentPassword':'Test-Only-Admin-Password!2026','newPassword':'Changed-Admin-Password!2026'}
        check(request('/auth/password','POST',admin_change,client='admin')[0]==200,'Admin can change its own password with the same rules')
        changed_bundle=data/'changed-password-backup'
        subprocess.run(['python3',str(ROOT/'scripts/backup.py'),'create','--data-dir',str(service_data),'--output',str(changed_bundle)],check=True,capture_output=True,timeout=15)
        changed_restore=data/'changed-password-restore'
        subprocess.run(['python3',str(ROOT/'scripts/backup.py'),'restore','--backup',str(changed_bundle),'--destination',str(changed_restore)],check=True,capture_output=True,timeout=15)
        stop('Orders.Service');stop('Inventory.Service');service_data=changed_restore
        start('Inventory.Service');start('Orders.Service');wait_ready()
        login('Admin',admin_change['newPassword']);login('Sales',winner);login('Warehouse',warehouse_change['newPassword'])
        check(all(request('/auth/me',client=role)[0]==200 for role in ('admin','sales','warehouse')),'Backup/restore preserves all changed passwords even when bootstrap credential file contains originals')
        # Exercise operations on restored data, including account/session isolation.
        def op(path,body,client='admin',method='POST'):
            return request(path,method,body,client=client)
        check(all(request('/'+route,client='sales')[0]==403 for route in ('staff','services','activity','warehouse/ledger')) and request('/customers',client='warehouse')[0]==403,'Restricted pages are also protected by API policies')
        check(request('/services')[1]['inventoryMs'] is not None,'Status checks read the inventory database over gRPC')
        status,category=op('/directory',{'kind':'category','name':'Thiết bị thử'},'warehouse')
        assert status==200
        status,supplier=op('/directory',{'kind':'supplier','name':'Nhà cung cấp thử','contact':'12345'})
        check(status==200 and all(x['kind']=='category' for x in request('/directory',client='sales')[1]['entries']),'Warehouse manages categories and Sales cannot see supplier contacts')
        status,managed=op('/products',{'sku':'OPS-01','name':'Kiểm thử kho','priceVnd':1234,'initialStock':3,'unit':'Hộp','categoryId':category['id']},'warehouse')
        check(status==201 and managed['unit']=='Hộp' and managed['categoryId']==category['id'],'Warehouse creates categorized products with a unit')
        editing_body={'name':'Kho A','version':managed['version'],'priceVnd':1234,'isActive':True}
        status,managed=op('/products/'+managed['id'],editing_body,'warehouse','PATCH')
        check(status==200 and managed['name']=='Kho A' and managed['unit']=='Hộp','Warehouse updates product without dropping metadata')
        other=create_product('OPS-02',1)
        def line(prod,n,cost=0):
            return {'productId':prod['id'],'quantity':n,'version':prod['version'],'unitCost':cost}
        def doc(kind,lines,sid=''):
            return {'id':str(uuid.uuid4()),'kind':kind,'lines':lines,'reason':'Phiếu thử','supplierId':sid}
        endpoint='/warehouse/documents'
        invalid=doc('out',[line(managed,2),line(other,2)])
        check(op(endpoint,invalid)[0]==409 and stock(managed['id'])==3 and stock(other['id'])==1,'Insufficient second line rolls back the entire manual issue')
        receipt=doc('in',[line(managed,5,550),line(other,1,400)],supplier['id'])
        check(op(endpoint,receipt,'sales')[0]==403 and op(endpoint,receipt,'warehouse')[0]==200 and stock(managed['id'])==8,'Warehouse posts multi-line supplier receipt')
        check(op(endpoint,receipt,'warehouse')[1]['replayed'] and op(endpoint,{**receipt,'reason':'Nội dung khác'},'warehouse')[0]==409 and stock(managed['id'])==8,'A receipt can be retried exactly once per document ID and body')
        check(op(endpoint,doc('count',[line(managed,0)]))[0]==409,'A stale count cannot overwrite newer inventory')
        def current(prod):return next(x for x in products() if x['id']==prod['id'])
        check(op(endpoint,doc('count',[line(current(managed),4)]))[0]==200 and stock(managed['id'])==4,'Stocktake applies the difference, not the absolute value as a delta')
        check(op(endpoint,doc('out',[line(current(managed),1)]))[0]==200 and stock(managed['id'])==3,'Manual issue deducts the exact quantity')
        ledger=request('/warehouse/ledger')[1]
        check(any(r['supplierId']==supplier['id'] and r['unitCost']==550 and r['before']==3 and r['after']==8 for r in ledger),'Ledger retains supplier, purchase cost and stock snapshots')
        settings={'name':'Kho thử','low':3,'high':25}
        check(op('/settings',settings,'sales','PATCH')[0]==403 and op('/settings',settings,'admin','PATCH')[0]==200 and request('/dashboard')[1]['inventory']['settings']==settings,'Only administrators change store name and alert thresholds')
        status,customer=op('/customers',{'name':'An Nguyễn','phone':'0123'},'sales')
        assert status==200
        body={'customerName':'An Nguyễn','customerId':customer['id'],'items':[{'productId':managed['id'],'quantity':2},{'productId':other['id'],'quantity':1}]}
        order_key=str(uuid.uuid4())
        status,placed=request('/orders','POST',body,order_key,client='sales')
        placed=terminal(placed['id'])
        check(placed['status']=='Accepted' and stock(managed['id'])==1 and request('/customers/'+customer['id']+'/orders')[1][0]['id']==placed['id'],'Customer history links to the real order by ID')
        cancel_path='/orders/'+placed['id']+'/cancel'
        reason={'reason':'Khách đổi ý'}
        check(op(cancel_path,reason,'warehouse')[0]==403 and op('/orders/'+rejected['id']+'/cancel',reason)[0]==409,'Warehouse cannot cancel and rejected orders cannot be refunded')
        stop('Inventory.Service')
        check(op(cancel_path,reason,'sales')[0]==202 and request('/orders/'+placed['id'])[1]['status']=='Cancelling' and request('/services')[1]['grpcMs'] is None,'Disconnected cancellation stays recoverable and status reports loss of gRPC')
        stop('Orders.Service');start('Inventory.Service');start('Orders.Service');wait_ready()
        deadline=time.monotonic()+20
        while time.monotonic()<deadline and request('/orders/'+placed['id'])[1]['status']!='Cancelled':time.sleep(.25)
        check(request('/orders/'+placed['id'])[1]['status']=='Cancelled' and stock(managed['id'])==3 and stock(other['id'])==2,'Restart completes the full refund on both lines')
        with sqlite3.connect(service_data/'orders/orders.db') as db:
            db.execute("UPDATE Cancellations SET Status='Cancelling' WHERE OrderId=?",(placed['id'],))
            db.execute("DELETE FROM OrderEvents WHERE OrderId=? AND Status='Cancelled'",(placed['id'],))
        with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
            responses=list(pool.map(lambda _:op(cancel_path,reason)[0],range(4)))
        check(all(code in (200,202) for code in responses) and stock(managed['id'])==3 and sum(r['kind']=='return' and r['orderId']==placed['id'] for r in request('/warehouse/ledger')[1])==2,'Concurrent retries after a committed refund never return units twice')
        check(request('/orders','POST',body,order_key,client='sales')[1]['status']=='Cancelled' and request('/orders/search?status=Cancelled')[1]['total']==1 and request('/dashboard')[1]['orders']['cancelled']==1,'Search, dashboard and duplicate submission reflect cancellation')
        updates=request('/dashboard')[1]['orders']['recent']
        check([o['status'] for o in updates if o['id']==placed['id']]==['Cancelled'],
              'Cancellation replaces the previous order notification without duplicates')
        staff={'username':'demo-staff','role':'Sales','password':'Temporary-Staff-Only-123','enabled':True}
        check(op('/staff',staff,'warehouse')[0]==403 and op('/staff',staff,method='POST')[0]==200 and op('/staff',staff)[0]==409,'Only Admin creates employees and duplicate usernames are rejected')
        employee=next(u for u in request('/staff')[1] if u['username']=='demo-staff')
        target='/staff/'+employee['id']
        login('demo-staff',staff['password'])
        check(op(target,{'role':'Warehouse','enabled':False},method='PATCH')[0]==200 and request('/auth/me',client='demo-staff')[0]==401,'Disabling staff revokes the existing session')
        clients['anon']['csrf']=request('/auth/csrf',client='anon')[1]['token']
        check(request('/auth/login','POST',{'username':'demo-staff','password':staff['password']},client='anon')[0]==401,'Disabled staff cannot log in')
        reset='Staff-Changed-Test-2026'
        assert op(target,{'role':'Warehouse','enabled':True,'password':reset},method='PATCH')[0]==200
        check(login('demo-staff',reset)['role']=='Warehouse' and op('/staff/'+admin['id'],{'role':'Sales','enabled':False},method='PATCH')[0]==409,'Reset and role change work, administrator cannot remove own access')
        check(op(target,{'role':'Sales','enabled':True},method='PATCH')[0]==200 and request('/auth/me',client='demo-staff')[0]==401
              and login('demo-staff',reset)['role']=='Sales' and request('/warehouse/ledger',client='demo-staff')[0]==403,
              'A role change revokes the old session and enforces the new permissions on login')
        check(any('demo-staff' in r['description'] for r in request('/activity')[1]['items']) and reset not in json.dumps(request('/activity')[1]),'Activity records the staff action without the password')
        print(f'\nALL {checks} INTEGRATION CHECKS PASSED',flush=True)
    except Exception:
        for path in data.glob('*.log'):
            print('\nLOG',path.name,'\n',path.read_text()[-6000:])
        raise
    finally:
        for name in list(processes):stop(name)
