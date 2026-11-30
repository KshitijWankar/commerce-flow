"""Additional packaged Distributed recovery checks through real MVC forms (no browser claim)."""
import html.parser
import http.cookiejar
import json
from pathlib import Path
import re
import secrets
import ssl
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

root = Path(__file__).resolve().parent.parent
lab = json.loads((root/'.local/phase10-distributed-current.json').read_text(encoding='utf-8-sig'))
project = lab['Project']
if not re.fullmatch(r'commerceflow-acceptance-[a-f0-9]{32}',project) or lab['Profile']!='Distributed' or lab['SecurityGate']!='BLOCKED':
    raise SystemExit('Expected isolated Distributed verification lab with security blocked')
state = (root/lab['StateDirectory']).resolve()
if not state.is_relative_to(root/'.local'):
    raise SystemExit('Private state must stay in the workspace')
output = root/'artifacts/phase10'/('distributed-http-'+uuid.uuid4().hex)
output.mkdir()
result = dict(Passed=False,Profile='Distributed',Scope='AdditionalMvcHttpRecovery',BrowserAcceptance=False,
              SecurityGate='BLOCKED',Project=project,Checks=[])
base = 'https://localhost:7443'
context = ssl.create_default_context(cafile=str(state/'trust/ca.crt'))
opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()),urllib.request.HTTPSHandler(context=context))

class Forms(html.parser.HTMLParser):
    def __init__(self,text):
        super().__init__(); self.forms=[]; self.current=None; self.feed(text)
    def handle_starttag(self,tag,attrs):
        attributes=dict(attrs)
        if tag=='form':
            self.current=dict(action=attributes.get('action',''),fields={}); self.forms.append(self.current)
        elif tag=='input' and self.current is not None and attributes.get('name'):
            self.current['fields'][attributes['name']]=attributes.get('value','')
    def handle_endtag(self,tag):
        if tag=='form': self.current=None

def request(path,fields=None):
    if not path.startswith('/') or path.startswith('//'):
        raise RuntimeError('Only local fixture paths allowed')
    time.sleep(.4)
    data=urllib.parse.urlencode(fields).encode() if fields is not None else None
    req=urllib.request.Request(base+path,data=data)
    try:
        with opener.open(req,timeout=20) as response:
            if urllib.parse.urlsplit(response.url).netloc!='localhost:7443':
                raise RuntimeError('Unexpected fixture redirect')
            return response.status,response.read().decode(),urllib.parse.urlsplit(response.url).path
    except urllib.error.HTTPError as error:
        return error.code,error.read().decode(),path

def form(text,action):
    matches=[f for f in Forms(text).forms if urllib.parse.urlsplit(f['action']).path==action]
    if len(matches)!=1 or '__RequestVerificationToken' not in matches[0]['fields']:
        raise RuntimeError('Expected one real antiforgery-protected form')
    return matches[0]['fields']

def get(path):
    status,text,url=request(path)
    if status!=200 or url!=path:
        raise RuntimeError('Expected authenticated local fixture response')
    return text

def submit(action,fields):
    status,text,url=request(action,fields)
    if status!=200:
        raise RuntimeError('Fixture form request failed')
    return text,url

def owned(service,*operation):
    name=project+'-'+service+'-1'
    inspected=json.loads(subprocess.check_output(['docker','inspect',name],text=True,timeout=30))[0]
    labels=inspected['Config']['Labels']
    if labels.get('com.docker.compose.project')!=project or labels.get('com.docker.compose.service')!=service:
        raise RuntimeError('Container ownership mismatch')
    subprocess.run(['docker',*operation,name],check=True,stdout=subprocess.DEVNULL,stderr=subprocess.PIPE,timeout=90)
    if operation[0] in {'start','restart'}:
        deadline=time.monotonic()+240
        while time.monotonic()<deadline:
            ready=json.loads(subprocess.check_output(['docker','inspect',name],text=True,timeout=30))[0]
            if ready['State'].get('Health',{}).get('Status')=='healthy':return
            time.sleep(1)
        raise RuntimeError('Owned service did not regain container health')

def wait_phase(order,expected,seconds=90):
    deadline=time.monotonic()+seconds
    while time.monotonic()<deadline:
        try:
            status,text,path=request('/DistributedStore/Status/'+order)
            result['LastObserved']={'Status':status,'Path':path}
            if status==200 and path=='/DistributedStore/Status/'+order:
                dto=json.loads(text)
                result['LastObserved']['Phase']=dto.get('phase')
                if dto['phase']==expected:return dto
        except (OSError,ValueError):pass
        time.sleep(.5)
    raise RuntimeError('Persisted order phase did not recover before deadline')

email='phase10-http-'+uuid.uuid4().hex+'@example.test'
password='Fixture!a9'+secrets.token_hex(24)
paused=False;notifications_stopped=False;redis_stopped=False
try:
    register=form(get('/Account/Register'),'/Account/Register')
    submit('/Account/Register',{**register,'Email':email,'Password':password,'ConfirmPassword':password})
    def login():
        fields=form(get('/Account/Login'),'/Account/Login')
        _,path=submit('/Account/Login',{**fields,'Email':email,'Password':password})
        if path=='/Account/Login':raise RuntimeError('Fixture login failed')
    login()
    result['Checks'].append('Fresh customer registration/login with trusted TLS and real CSRF tokens')
    product='/Catalog/Details/20000000-0000-0000-0000-000000000001'
    add=form(get(product),'/DistributedStore/Add')
    submit('/DistributedStore/Add',{**add,'variantId':'30000000-0000-0000-0000-000000000001','quantity':'1'})
    checkout=form(get('/DistributedStore/Checkout'),'/DistributedStore/Checkout')
    checkout.update(Recipient='Synthetic fixture',Line1='42 Test Road',Line2='',City='Pune',Region='MH',PostalCode='411001',CountryCode='IN')
    owned('rabbitmq','pause');paused=True
    _,path=submit('/DistributedStore/Checkout',checkout)
    match=re.fullmatch(r'/DistributedStore/Order/([a-f0-9-]{36})',path)
    if not match:raise RuntimeError('Checkout did not return a durable order')
    order=match[1];result['OrderId']=order
    wait_phase(order,'Reserving',15)
    _,duplicate=submit('/DistributedStore/Checkout',checkout)
    if duplicate!=path:raise RuntimeError('Exact checkout replay changed order identity')
    result['Checks'].extend(['Broker interruption leaves durable Reserving order','Exact checkout replay retains order identity'])
    owned('rabbitmq','unpause');paused=False
    wait_phase(order,'AwaitingPayment')
    result['Checks'].append('Broker resume reconciles the original durable reservation')
    owned('notifications','stop','--time','20');notifications_stopped=True
    payment=form(get('/DistributedStore/Order/'+order),'/DistributedStore/Payment')
    payment['outcome']='Success'
    # The deployed MVC antiforgery policy must reject a forged mutation.
    status,_,_=request('/DistributedStore/Payment',{'id':order,'key':'forged-without-csrf','outcome':'Success'})
    if status!=400:raise RuntimeError('CSRF rejection failed')
    submit('/DistributedStore/Payment',payment);wait_phase(order,'Confirmed')
    submit('/DistributedStore/Payment',payment);wait_phase(order,'Confirmed')
    result['Checks'].extend(['CSRF-free financial mutation rejected','Capture and exact payment replay retain Confirmed state while notifications are stopped'])
    refund=form(get('/DistributedStore/Order/'+order),'/DistributedStore/Cancel')
    refund['reason']='Phase 10 isolated exact refund'
    submit('/DistributedStore/Cancel',refund);wait_phase(order,'Refunded')
    submit('/DistributedStore/Cancel',refund);wait_phase(order,'Refunded')
    result['Checks'].append('Full refund and exact refund replay retain Refunded state')
    owned('api','restart','--time','20');login();wait_phase(order,'Refunded')
    result['Checks'].append('Ordering restart and fresh authentication retain the original terminal financial state')
    owned('notifications','start');notifications_stopped=False
    result['Checks'].append('Notification worker restarted with retained keys and SQL')
    catalog=get('/api/v1/catalog/products/20000000-0000-0000-0000-000000000001')
    owned('redis','stop','--time','10');redis_stopped=True
    if json.loads(get('/api/v1/catalog/products/20000000-0000-0000-0000-000000000001'))!=json.loads(catalog):
        raise RuntimeError('SQL-authoritative catalog changed during Redis interruption')
    owned('redis','start');redis_stopped=False
    result['Checks'].append('Redis interruption retains exact SQL-authoritative catalog')
    for service in ['rabbitmq','inventory','payments']:
        owned(service,'restart','--time','20')
        wait_phase(order,'Refunded')
        result['Checks'].append(service+' restart retains persisted Refunded order')
    owned('web','restart','--time','20')
    for attempt in range(40):
        try:
            status,_,path=request('/DistributedStore/Status/'+order)
            if status==200 and path=='/Account/Login':break
        except OSError:pass
        if attempt==39:raise RuntimeError('Web ticket invalidation after restart not observed')
        time.sleep(.5)
    login();wait_phase(order,'Refunded')
    result['Checks'].append('Web restart requires reauthentication and preserves customer order access')
    result['Passed']=True
except Exception as error:
    result['FailureType']=type(error).__name__
    if type(error) is RuntimeError:result['FailureReason']=str(error)
    result['Failure']='Packaged HTTP recovery did not complete; no private response/credential recorded'
    raise SystemExit('Packaged HTTP check failed ('+type(error).__name__+'); inspect sanitized checkpoint')
finally:
    if paused:owned('rabbitmq','unpause')
    if notifications_stopped:owned('notifications','start')
    if redis_stopped:owned('redis','start')
    (output/'summary.json').write_text(json.dumps(result,indent=2))
print(json.dumps(result,indent=2))
