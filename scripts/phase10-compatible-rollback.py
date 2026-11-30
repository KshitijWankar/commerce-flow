"""Isolated A -> B -> A API image compatibility; no migration, promotion or volume reset."""
import html.parser
import http.cookiejar
import ipaddress
import json
import os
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

root=Path(__file__).resolve().parent.parent
lab=json.loads((root/'.local/phase10-distributed-current.json').read_text(encoding='utf-8-sig'))
project=lab['Project'];state=(root/lab['StateDirectory']).resolve()
if not re.fullmatch(r'commerceflow-acceptance-[a-f0-9]{32}',project) or lab['Profile']!='Distributed' or not state.is_relative_to(root/'.local'):
    raise SystemExit('Expected the owned Distributed verification lab')
run=uuid.uuid4().hex
output=root/'artifacts/phase10'/('compatible-rollback-'+run);output.mkdir()
report=dict(Passed=False,SecurityGate='BLOCKED',Promoted=False,Scope='LocalApiPackagingImageRollback',
            Project=project,SchemaDowngradePerformed=False,VolumesRemoved=False,Checks=[])
def docker(*args):
    return subprocess.check_output(['docker',*args],text=True,stderr=subprocess.PIPE,timeout=300).strip()
old=json.loads(docker('image','inspect','commerceflow/api:phase10-local'))[0]
alternate=json.loads(docker('image','inspect','commerceflow/api:phase10-remediation'))[0]
base=json.loads((root/'artifacts/phase10/remediation/aspnet-azurelinux-base-retry-audit/summary.json').read_text())
if old['Id']==alternate['Id'] or alternate['Config']['User']!='1654' or not base['Passed'] or alternate['RootFS']['Layers'][:len(base['RootFsDiffIds'])]!=base['RootFsDiffIds']:
    raise SystemExit('Expected distinct, non-root, reviewed-base API packaging artifacts')
report.update(PreviousImageId=old['Id'],AlternateImageId=alternate['Id'],AlternateApplicationSecurityAccepted=False)
environment=os.environ.copy()
environment.update(CF_STATE=str(state),CF_PROFILE='Distributed',CF_CACHE_MODE='Redis',CF_RELEASE='phase10-local',
    CF_SQL_IMAGE=(state/'sql-image.txt').read_text().strip(),CF_EXPECTED_DEPLOYMENT_ID=(state/'deployment-id').read_text().strip())
network=json.loads(docker('network','inspect',project+'_private'))[0]
gateway=json.loads(docker('inspect',project+'-gateway-1'))[0]
environment['CF_PRIVATE_SUBNET']=network['IPAM']['Config'][0]['Subnet']
endpoint=gateway['NetworkSettings']['Networks'][project+'_private']
environment['CF_GATEWAY_IP']=(endpoint.get('IPAMConfig') or {}).get('IPv4Address') or str(ipaddress.ip_network(environment['CF_PRIVATE_SUBNET']).network_address+10)
powershell=str(Path(os.environ['SystemRoot'])/'System32/WindowsPowerShell/v1.0/powershell.exe')
count=0
def deploy(action):
    global count
    count+=1
    stdout=output/(str(count)+'-'+action+'.stdout.log');stderr=output/(str(count)+'-'+action+'.stderr.log')
    with stdout.open('w') as out,stderr.open('w') as err:
        subprocess.run([powershell,'-NoProfile','-File',str(root/'scripts/deploy-phase10.ps1'),'-Action',action,
          '-Profile','Distributed','-Project',project,'-StateDirectory',lab['StateDirectory'],'-AcceptanceFixture'],
          cwd=root,env=environment,stdout=out,stderr=err,check=True,timeout=600)
    if action=='Snapshot':
        path=Path(stdout.read_text().strip().splitlines()[-1])
        if not path.is_relative_to(root/'artifacts/phase10') or not path.exists():raise RuntimeError('Owned snapshot output missing')
        return path

override=state/('rollback-'+run+'.yml')
override.write_text('services:\n  api:\n    image: '+alternate['Id']+'\n    pull_policy: never\n')
compose=['compose','-p',project,'-f','infra/compose/compose.yml','-f','infra/compose/acceptance.yml','-f',str(override),'--profile','distributed']
class Forms(html.parser.HTMLParser):
    def __init__(self,text):super().__init__();self.forms=[];self.current=None;self.feed(text)
    def handle_starttag(self,tag,attrs):
        a=dict(attrs)
        if tag=='form':self.current={'action':a.get('action'),'fields':{}};self.forms.append(self.current)
        elif tag=='input' and self.current is not None and a.get('name'):self.current['fields'][a['name']]=a.get('value','')
    def handle_endtag(self,tag):
        if tag=='form':self.current=None
opener=urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()),
    urllib.request.HTTPSHandler(context=ssl.create_default_context(cafile=str(state/'trust/ca.crt'))))
def request(path,fields=None):
    time.sleep(.4)
    try:
        data=urllib.parse.urlencode(fields).encode() if fields is not None else None
        with opener.open(urllib.request.Request('https://localhost:7443'+path,data=data),timeout=20) as response:
            if urllib.parse.urlsplit(response.url).netloc!='localhost:7443':raise RuntimeError('Unexpected redirect')
            return response.status,response.read().decode(),urllib.parse.urlsplit(response.url).path
    except urllib.error.HTTPError as error:return error.code,error.read().decode(),path
def fields(path):
    status,text,final=request(path)
    if status!=200 or final!=path:raise RuntimeError('Fixture form unavailable')
    forms=[f for f in Forms(text).forms if f['action']==path]
    if len(forms)!=1 or '__RequestVerificationToken' not in forms[0]['fields']:raise RuntimeError('Real CSRF form required')
    return forms[0]['fields']
email='rollback-'+run+'@example.test';password='Fixture!a9'+secrets.token_hex(24)
def verify_access(label):
    form=fields('/Account/Login')
    status,_,path=request('/Account/Login',{**form,'Email':email,'Password':password})
    if status!=200 or path=='/Account/Login':raise RuntimeError('Actual JWT-backed login failed')
    checks=[('/DistributedStore/Cart',200,None),('/DistributedAdmin',403,None),
      ('/api/v2/commerce/cart',401,None),('/DistributedStore/Payment',400,{'id':str(uuid.uuid4()),'key':'no-csrf','outcome':'Success'})]
    for path,expected,body in checks:
        actual,_,final=request(path,body)
        if actual!=expected or final!=path:raise RuntimeError('Compatibility authorization/CSRF check failed')
        report['Checks'].append({'ImageStage':label,'Path':path,'Status':actual})
def compare(before,after,label):
    target=output/(label+'-comparison.json')
    subprocess.run(['python','scripts/compare-phase10-snapshots.py',str(before),str(after),'--output',str(target)],cwd=root,check=True,timeout=30,stdout=subprocess.DEVNULL)
def verify_container(image):
    running=json.loads(docker('inspect',project+'-api-1'))[0]
    if running['Config']['Labels'].get('com.docker.compose.project')!=project or running['State'].get('Health',{}).get('Status')!='healthy':
        raise RuntimeError('Owned API image not healthy')
    actual=json.loads(docker('image','inspect',running['Image']))[0]
    if actual['RootFS']['Layers']!=image['RootFS']['Layers']:raise RuntimeError('Unexpected API image layers')

swapped=False
try:
    deploy('Up');verify_container(old)
    register=fields('/Account/Register')
    request('/Account/Register',{**register,'Email':email,'Password':password,'ConfirmPassword':password})
    verify_access('A-before')
    before=deploy('Snapshot')
    deploy('Up')
    swapped=True
    subprocess.run(['docker',*compose,'up','-d','--no-deps','--no-build','--pull','never','--wait','--wait-timeout','240','api'],
      cwd=root,env=environment,check=True,stdout=subprocess.DEVNULL,stderr=subprocess.PIPE,timeout=300)
    verify_container(alternate)
    verify_access('B-alternate')
    during=deploy('Snapshot');compare(before,during,'alternate-schema-compatible')
    # Up uses the recorded original images and runs the schema/permission gate
    # before any admission. It does not invoke Migrate or Seed.
    deploy('Up');swapped=False;verify_container(old)
    verify_access('A-rolled-back')
    after=deploy('Snapshot');compare(before,after,'rollback-preserved-data')
    if json.loads(docker('image','inspect','commerceflow/api:phase10-local'))[0]['Id']!=old['Id']:
        raise RuntimeError('Original image tag changed')
    report.update(Passed=True,DistinctImageIdsVerified=True,AllSqlRowHmacsUnchanged=True,
        AuthenticatedAccessOnBothImages=True,OriginalImageSelectedAfterRollback=True)
except Exception as error:
    report['FailureType']=type(error).__name__
    if type(error) is RuntimeError:report['FailureReason']=str(error)
    raise SystemExit('Isolated image rollback did not pass ('+type(error).__name__+'); inspect sanitized evidence')
finally:
    try:
        if swapped:deploy('Up');verify_container(old)
        deploy('Stop');report['CleanupStoppedOwnedProject']=True
    except Exception:
        report['Passed']=False;report['CleanupStoppedOwnedProject']=False
    (output/'summary.json').write_text(json.dumps(report,indent=2))
print(json.dumps(report,indent=2))
