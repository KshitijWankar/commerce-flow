"""Scan application/dependency/operator images; retain failures without CVE ignores."""
import json
import re
import subprocess
import sys
import ctypes
from datetime import datetime, timezone
from pathlib import Path

project, output = sys.argv[1:3]
flags = set(sys.argv[3:])
if flags - {'--static','--preflight-only'}:
    raise SystemExit('Expected --static and/or --preflight-only')
static = '--static' in flags
if not re.fullmatch(r'commerceflow-acceptance-[a-f0-9]{32}', project): raise SystemExit('Expected an owned acceptance project')
run = Path(output).resolve()
run.mkdir(parents=True, exist_ok=True)
status = {'Passed': False, 'Complete': False, 'Stage': 'Preflight', 'StartedAtUtc': datetime.now(timezone.utc).isoformat()}
(run / 'status.json').write_text(json.dumps(status, indent=2))
if sys.platform == 'win32':
    class MemoryStatus(ctypes.Structure):
        _fields_ = [('length', ctypes.c_ulong), ('load', ctypes.c_ulong)] + [(name, ctypes.c_ulonglong) for name in ['total_physical','available_physical','total_page','available_page','total_virtual','available_virtual','extended_virtual']]
    memory = MemoryStatus()
    memory.length = ctypes.sizeof(memory)
    if not ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(memory)):
        raise SystemExit('Cannot establish host memory headroom; scan not started.')
    status.update(AvailableHostBytes=memory.available_physical, RequiredAvailableHostBytes=2*1024**3)
    (run / 'status.json').write_text(json.dumps(status, indent=2))
    if memory.available_physical < status['RequiredAvailableHostBytes']:
        raise SystemExit('Image scans require 2 GiB of available host RAM. No scanner/container/build was started.')
if '--preflight-only' in flags:
    status.update(Stage='Host preflight passed; image scanning was not requested', PreflightPassed=True)
    (run / 'status.json').write_text(json.dumps(status, indent=2))
    print('Host preflight passed; no image vulnerability/SBOM coverage is claimed.')
    raise SystemExit(0)
cache = Path('.local/phase10-trivy-cache').resolve()
cache.mkdir(parents=True, exist_ok=True)
scanner = 'aquasec/trivy@sha256:91bcccab7cb503127b0d792db7c652c4e556c9ff30eeb0908b6ae1980d7727ad'
present = subprocess.run(['docker', 'image', 'inspect', '--format', '{{.Id}}', scanner], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
if present.returncode:
    subprocess.run(['docker', 'pull', scanner], check=True)
scanner_digest = json.loads(subprocess.check_output(['docker', 'image', 'inspect', scanner, '--format', '{{json .RepoDigests}}'], text=True))[0]
scanner_base = ['docker', 'run', '--rm', '--cpus', '1', '--memory', '1g', '--mount', f'type=bind,source={cache},target=/root/.cache/trivy', scanner_digest, 'image', '--timeout', '15m', '--no-progress']
# Fetch once before saving large images; an unavailable advisory database must
# fail the gate without repeated image exports or ten download retries.
database = subprocess.run(scanner_base + ['--download-db-only'])
if database.returncode:
    status.update(Stage='Vulnerability database download failed', Scanner=scanner_digest)
    (run / 'status.json').write_text(json.dumps(status, indent=2))
    raise SystemExit('Vulnerability database unavailable; image scan coverage remains incomplete.')
targets = []
if static:
    pins = json.loads(Path('infra/compose/images.json').read_text(encoding='utf-8-sig'))['Images']
    for service in ['api','web','gateway','inventory','payments','notifications']:
        targets.append((service, 'commerceflow/' + service + ':phase10-local'))
    targets.extend([('sql', pins['sqlObserved']), ('redis', pins['redis']), ('rabbitmq', pins['rabbitmq'])])
else:
    containers = subprocess.check_output(['docker', 'ps', '--filter', 'label=com.docker.compose.project=' + project, '--format', '{{.ID}}'], text=True).split()
    for container in containers:
        inspected = json.loads(subprocess.check_output(['docker', 'inspect', container], text=True))[0]
        targets.append((inspected['Config']['Labels']['com.docker.compose.service'], inspected['Image']))
manifest = []
targets.append(('operator', 'commerceflow/operator:phase10-local'))
required = {'api','web','gateway','inventory','payments','notifications','sql','redis','rabbitmq','operator'}
(run / 'status.json').write_text(json.dumps({'Passed': False, 'Complete': False, 'Stage': 'Scanning', 'Scanner': scanner_digest}, indent=2))
for service, reference in targets:
    inspected = json.loads(subprocess.check_output(['docker', 'image', 'inspect', reference], text=True))[0]
    image_id = inspected['Id']
    archive = run / f'{service}-image.tar'
    subprocess.run(['docker', 'image', 'save', '-o', str(archive), image_id], check=True)
    base = ['docker', 'run', '--rm', '--cpus', '1', '--memory', '1g', '--mount', f'type=bind,source={run},target=/scan', '--mount', f'type=bind,source={cache},target=/root/.cache/trivy', scanner_digest, 'image', '--timeout', '15m', '--no-progress', '--input', f'/scan/{archive.name}']
    report = run / f'{service}-vulnerabilities.json'
    sbom = run / f'{service}-sbom.cdx.json'
    report.unlink(missing_ok=True)
    sbom.unlink(missing_ok=True)
    try:
        scan = subprocess.run(base + ['--scanners', 'vuln', '--exit-code', '1', '--severity', 'UNKNOWN,LOW,MEDIUM,HIGH,CRITICAL', '--format', 'json', '--output', f'/scan/{service}-vulnerabilities.json'])
        inventory = subprocess.run(base + ['--format', 'cyclonedx', '--output', f'/scan/{service}-sbom.cdx.json'])
        findings = None
        if report.exists():
            data = json.loads(report.read_text())
            if data.get('SchemaVersion') == 2:
                findings = sum(len(result.get('Vulnerabilities') or []) for result in data.get('Results', []))
        complete = findings is not None and scan.returncode == (1 if findings else 0)
        sbom_complete = inventory.returncode == 0 and sbom.exists() and json.loads(sbom.read_text()).get('bomFormat') == 'CycloneDX'
    finally:
        archive.unlink(missing_ok=True)
    manifest.append({'Service': service, 'ImageId': image_id, 'NonRoot': inspected['Config'].get('User', '').split(':')[0] not in ['', '0', 'root'], 'ScanCompleted': complete, 'Vulnerabilities': findings, 'SbomCompleted': sbom_complete})
    (run / 'image-manifest.json').write_text(json.dumps({'Passed': False, 'Complete': False, 'Scanner': scanner_digest, 'Images': manifest}, indent=2))
    print(f'{service}: scan completed={complete}; reported vulnerabilities={findings}; SBOM completed={sbom_complete}', flush=True)
    if not complete or not sbom_complete:
        (run / 'status.json').write_text(json.dumps({'Passed': False, 'Complete': False, 'Stage': 'Scanner infrastructure failure', 'Scanner': scanner_digest, 'Images': manifest}, indent=2))
        raise SystemExit('Scanner infrastructure/SBOM failure; full coverage remains unverified. Fix access/resources before retrying.')
covered = {x['Service'] for x in manifest} == required and len(manifest) == len(required)
complete = covered and all(x['ScanCompleted'] and x['SbomCompleted'] for x in manifest)
passed = complete and all(x['Vulnerabilities'] == 0 for x in manifest) and all(x['NonRoot'] for x in manifest if x['Service'] in {'api','web','gateway','inventory','payments','notifications','operator'})
summary = {'Passed': passed, 'Complete': complete, 'Scanner': scanner_digest, 'Images': manifest}
(run / 'image-manifest.json').write_text(json.dumps(summary, indent=2))
(run / 'status.json').write_text(json.dumps(summary, indent=2))
if not passed: raise SystemExit('Image vulnerability/SBOM/non-root gate failed; review retained reports. No findings were suppressed.')
