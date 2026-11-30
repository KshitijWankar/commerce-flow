"""Focused real Redis TLS/ACL/restart compatibility, with no SQL or existing volumes."""
import argparse
import ctypes
import hashlib
import json
import os
from pathlib import Path
import secrets
import shutil
import socket
import ssl
import subprocess
import time
import uuid

parser = argparse.ArgumentParser()
parser.add_argument('state', type=Path)
parser.add_argument('audit', type=Path)
args = parser.parse_args()
if os.name != 'nt':
    raise SystemExit('This focused host probe requires Windows private-directory ACLs; Linux CI uses its isolated fixtures')
root = Path(__file__).resolve().parent.parent
state = args.state.resolve()
if not state.is_relative_to(root / '.local'):
    raise SystemExit('Expected private workspace deployment state')
audit = json.loads((args.audit / 'summary.json').read_text())
if not audit.get('Passed') or not audit.get('Complete') or audit.get('Vulnerabilities') != 0:
    raise SystemExit('A complete clean candidate image scan is required')
image = audit['ImageId']
run_id = uuid.uuid4().hex
name = 'commerceflow-acceptance-' + run_id + '-redis-candidate'
private = root / '.local' / ('phase10-redis-candidate-' + run_id)
output = root / 'artifacts/phase10' / ('redis-candidate-' + run_id)
output.mkdir()
result = dict(Passed=False, CleanupPassed=False, Scope='RedisCandidateOnly', ImageId=image, Checks=[])

def save():
    (output / 'summary.json').write_text(json.dumps(result, indent=2))

def docker(*argv):
    return subprocess.check_output(['docker', *argv], text=True, stderr=subprocess.PIPE).strip()

def connect(hostname='redis', trusted=True):
    context = ssl.create_default_context(cafile=str(private / 'ca.crt')) if trusted else ssl.create_default_context()
    raw = socket.create_connection(('127.0.0.1', port), timeout=4)
    try:
        return context.wrap_socket(raw, server_hostname=hostname)
    except BaseException:
        raw.close()
        raise

def command(connection, *words):
    # RESP arguments, including AUTH, travel only inside the TLS connection.
    encoded = [word.encode() for word in words]
    payload = b'*' + str(len(encoded)).encode() + b'\r\n'
    for word in encoded:
        payload += b'$' + str(len(word)).encode() + b'\r\n' + word + b'\r\n'
    connection.sendall(payload)
    line = bytearray()
    while not line.endswith(b'\r\n'):
        chunk = connection.recv(1)
        if not chunk:
            raise RuntimeError('Redis closed the TLS stream')
        line.extend(chunk)
    if line.startswith(b'$') and int(line[1:-2]) >= 0:
        remaining = int(line[1:-2]) + 2
        body = bytearray()
        while len(body) < remaining:
            chunk = connection.recv(remaining - len(body))
            if not chunk:
                raise RuntimeError('Incomplete Redis bulk response')
            body.extend(chunk)
        return bytes(body[:-2])
    return bytes(line[:-2])

created = False
container_image = None
save()
try:
    if os.name == 'nt':
        class Memory(ctypes.Structure):
            _fields_ = [('length',ctypes.c_ulong),('load',ctypes.c_ulong)] + [(n,ctypes.c_ulonglong) for n in ['total','available','pt','pa','vt','va','ext']]
        memory = Memory(); memory.length = ctypes.sizeof(memory)
        if not ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(memory)):
            raise RuntimeError('Cannot verify host memory')
        result['AvailableHostBytes'] = memory.available
        result['Stage'] = 'Memory preflight'
        save()
        if memory.available < 2*1024**3:
            raise RuntimeError('Require 2 GiB available host RAM; no fixture started')
    inspected = json.loads(docker('image', 'inspect', image))[0]
    if inspected['Id'] != image or inspected['Config']['User'] != '999:999':
        raise RuntimeError('Unexpected candidate image identity/user')
    private.mkdir()
    if os.name == 'nt':
        identity = subprocess.check_output(['whoami'], text=True).strip()
        subprocess.run(['icacls.exe', str(private), '/inheritance:r', '/grant:r', identity+':(OI)(CI)F'], check=True, stdout=subprocess.DEVNULL)
    for source, target in [('trust/ca.crt','ca.crt'),('tls/redis.crt','redis.crt'),('tls/redis.key','redis.key')]:
        shutil.copyfile(state / source, private / target)
    password = secrets.token_hex(32)
    digest = hashlib.sha256(password.encode()).hexdigest()
    (private / 'users.acl').write_text('user default off\nuser cf_cache on #'+digest+' ~cf:* +ping +get +set\n')
    docker('run','-d','--name',name,'--label','com.commerceflow.fixture='+run_id,
           '--user','999:999','--read-only','--cap-drop','ALL','--security-opt','no-new-privileges:true',
           '--memory','128m','--cpus','0.5','--tmpfs','/data','--tmpfs','/tmp',
           '--publish','127.0.0.1::6380','--mount',f'type=bind,source={private},target=/run/candidate,readonly',
           image,'redis-server','--port','0','--tls-port','6380','--tls-cert-file','/run/candidate/redis.crt',
           '--tls-key-file','/run/candidate/redis.key','--tls-ca-cert-file','/run/candidate/ca.crt',
           '--tls-auth-clients','no','--aclfile','/run/candidate/users.acl','--save','','--appendonly','no')
    created = True
    running = json.loads(docker('inspect',name))[0]
    container_image = running['Image']
    binding = running['NetworkSettings']['Ports']['6380/tcp']
    if len(binding) != 1 or binding[0]['HostIp'] != '127.0.0.1':
        raise RuntimeError('Fixture port must be loopback-only')
    port = int(binding[0]['HostPort'])
    for attempt in range(30):
        try:
            with connect() as connection:
                assert command(connection,'PING').startswith(b'-NOAUTH')
            break
        except (OSError, AssertionError):
            if attempt == 29:
                raise
            time.sleep(0.5)
    result['Checks'].append('TLS with trusted CA; anonymous access denied')
    for hostname, trusted in [('wrong.example',True),('redis',False)]:
        try:
            with connect(hostname, trusted):
                raise RuntimeError('Invalid TLS peer accepted')
        except ssl.SSLCertVerificationError:
            result['Checks'].append('Wrong hostname rejected' if trusted else 'Untrusted CA rejected')
    with connect() as connection:
        assert command(connection,'AUTH','cf_cache',password) == b'+OK'
        assert command(connection,'SET','cf:phase10:'+run_id,'candidate') == b'+OK'
        assert command(connection,'GET','cf:phase10:'+run_id) == b'candidate'
        assert command(connection,'SET','outside:'+run_id,'candidate').startswith(b'-NOPERM')
        assert command(connection,'CONFIG','GET','*').startswith(b'-NOPERM')
    result['Checks'].extend(['Authenticated cache read/write','Foreign namespace denied','Administrative command denied'])
    docker('restart','--time','10',name)
    with connect() as connection:
        assert command(connection,'AUTH','cf_cache',password) == b'+OK'
        assert command(connection,'GET','cf:phase10:'+run_id) == b'$-1'
        assert command(connection,'SET','cf:phase10:'+run_id,'reconnected') == b'+OK'
    result['Checks'].append('TLS/auth reconnect after restart; disposable cache loss confirmed')
    result['Passed'] = True
except Exception as error:
    # Do not include connection arguments, password or raw responses in artifacts.
    result['FailureType'] = type(error).__name__
    result['Failure'] = 'Candidate check did not complete; inspect capacity and fixture configuration privately.'
    raise
finally:
    if created:
        owned = json.loads(docker('inspect',name))[0]
        if owned['Config']['Labels'].get('com.commerceflow.fixture') != run_id or owned['Image'] != container_image:
            result['Passed'] = False
            save()
            raise RuntimeError('Fixture ownership changed; cleanup refused')
        docker('rm','-f',name)  # Exact owned disposable container; no volumes created or removed.
        result['CleanupPassed'] = True
    save()
print(json.dumps(result,indent=2))
