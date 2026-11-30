"""Read-only ingress checks and a catalog persistence/restart check on an owned lab."""
import json
import re
import ssl
import subprocess
import sys
import time
import urllib.error
import urllib.request
from pathlib import Path

project, state, output = sys.argv[1:]
if not re.fullmatch(r'commerceflow-acceptance-[a-f0-9]{32}', project):
    raise SystemExit('Packaged interruption checks require a newly owned acceptance project')
context = ssl.create_default_context(cafile=str(Path(state) / 'trust/ca.crt'))
def request(path, method='GET', headers=None, body=None):
    req = urllib.request.Request('https://localhost:7443' + path, data=body, method=method, headers=headers or {})
    try:
        with urllib.request.urlopen(req, context=context, timeout=5) as response:
            return response.status, response.read()
    except urllib.error.HTTPError as error:
        return error.code, error.read()

evidence = []
for path, method, headers, body, expected in [
    ('/health/live', 'GET', None, None, 200),
    ('/api/v1/catalog/products', 'GET', None, None, 200),
    ('/api/v2/commerce/cart', 'GET', None, None, 401),
    ('/openapi/v1.json', 'GET', None, None, 404),
    ('/internal/v1/notification-hints', 'GET', None, None, 404),
    ('/health/ready', 'GET', None, None, 404),
    ('/api/v1/admin/system/health', 'GET', None, None, 404),
    ('/', 'GET', {'X-Forwarded-Host': 'attacker.example'}, None, 400),
    ('/Account/Login', 'POST', {'Content-Type': 'application/x-www-form-urlencoded'}, b'Email=synthetic%40example.test', 400),
]:
    actual, content = request(path, method, headers, body)
    if actual != expected: raise SystemExit(f'Packaged route check failed: {method} {path} expected {expected}, observed {actual}')
    if any(x in content for x in [b'StackTrace', b'SqlConnectionString', b'DeveloperExceptionPage']):
        raise SystemExit('Sensitive exception details reached ingress')
    evidence.append({'Path': path, 'Method': method, 'Status': actual})
status, before = request('/api/v1/catalog/products/20000000-0000-0000-0000-000000000001')
if status != 200: raise SystemExit('Seeded catalog persistence prerequisite failed')
for service in ['api', 'notifications', 'web']:
    name = project + '-' + service + '-1'
    labels = json.loads(subprocess.check_output(['docker', 'inspect', '--format', '{{json .Config.Labels}}', name], text=True))
    if labels.get('com.docker.compose.project') != project or labels.get('com.docker.compose.service') != service:
        raise SystemExit('Container owner mismatch')
    subprocess.run(['docker', 'restart', '--time', '45', name], check=True, stdout=subprocess.DEVNULL)
    deadline = time.monotonic() + 90
    while True:
        try:
            current, after = request('/api/v1/catalog/products/20000000-0000-0000-0000-000000000001')
            if current == 200 and json.loads(after) == json.loads(before): break
        except (urllib.error.URLError, TimeoutError): pass
        if time.monotonic() >= deadline: raise SystemExit('Catalog did not recover with identical persisted product after restart')
        time.sleep(0.5)
    evidence.append({'Restarted': service, 'PersistedCatalogUnchanged': True})
# This does not claim financial restore/rollback: those gates remain separate.
Path(output, 'container-ingress-restart.json').write_text(json.dumps({'Passed': True, 'Checks': evidence, 'FinancialRestoreVerified': False}, indent=2))
