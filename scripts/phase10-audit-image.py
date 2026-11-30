"""Audit one immutable candidate without weakening the ten-image acceptance gate."""
import argparse
import ctypes
import json
import re
import subprocess
from datetime import datetime, timezone
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument('reference')
parser.add_argument('service')
parser.add_argument('output', type=Path)
args = parser.parse_args()
root = Path(__file__).resolve().parent.parent
run = args.output.resolve()
if not run.is_relative_to(root / 'artifacts/phase10') or not re.fullmatch(r'[a-z][a-z0-9-]+', args.service):
    raise SystemExit('Expected a scoped Phase 10 candidate report')
if not re.fullmatch(r'(?:[a-zA-Z0-9./:_-]+@)?sha256:[a-f0-9]{64}', args.reference):
    raise SystemExit('Use an immutable registry digest or local image ID')
if run.exists():
    raise SystemExit('Do not overwrite an existing candidate audit')
run.mkdir(parents=True)
state = {'Passed':False,'Complete':False,'FullPhase10GatePassed':False,'Scope':'SingleImageCandidate','Service':args.service,'Reference':args.reference,'StartedAtUtc':datetime.now(timezone.utc).isoformat()}
def save():
    (run / 'summary.json').write_text(json.dumps(state,indent=2))
save()
if __import__('sys').platform == 'win32':
    class Memory(ctypes.Structure):
        _fields_ = [('length',ctypes.c_ulong),('load',ctypes.c_ulong)] + [(name,ctypes.c_ulonglong) for name in ['total','available','page_total','page_available','virtual_total','virtual_available','extended']]
    memory=Memory(); memory.length=ctypes.sizeof(memory)
    if not ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(memory)):
        raise SystemExit('Memory headroom could not be verified')
    state['AvailableHostBytes']=memory.available;save()
    if memory.available < 2*1024**3:
        raise SystemExit('Require 2 GiB available host RAM before image auditing')
scanner='aquasec/trivy@sha256:91bcccab7cb503127b0d792db7c652c4e556c9ff30eeb0908b6ae1980d7727ad'
cache=(root / '.local/phase10-trivy-cache').resolve()
cache.mkdir(parents=True,exist_ok=True)
image=json.loads(subprocess.check_output(['docker','image','inspect',args.reference],text=True))[0]
state.update(ImageId=image['Id'],RepoDigests=image.get('RepoDigests',[]),RootFsDiffIds=image['RootFS']['Layers'],ConfiguredUser=image['Config'].get('User',''),Scanner=scanner)
save()
archive=run / 'image.tar'
try:
    subprocess.run(['docker','image','save','-o',str(archive),args.reference],check=True)
    command=['docker','run','--rm','--cpus','1','--memory','1g','--mount',f'type=bind,source={run},target=/scan','--mount',f'type=bind,source={cache},target=/root/.cache/trivy',scanner,'image','--timeout','15m','--no-progress','--input','/scan/image.tar']
    scan=subprocess.run(command+['--scanners','vuln','--severity','UNKNOWN,LOW,MEDIUM,HIGH,CRITICAL','--exit-code','1','--format','json','--output','/scan/vulnerabilities.json'])
    sbom=subprocess.run(command+['--format','cyclonedx','--output','/scan/sbom.cdx.json'])
    report=json.loads((run/'vulnerabilities.json').read_text())
    if report.get('SchemaVersion') != 2:
        raise SystemExit('Unsupported scanner evidence')
    findings=[v for result in report.get('Results',[]) for v in result.get('Vulnerabilities',[])]
    sbom_ok=sbom.returncode==0 and json.loads((run/'sbom.cdx.json').read_text()).get('bomFormat')=='CycloneDX'
    complete=scan.returncode==(1 if findings else 0) and sbom_ok
    state.update(Complete=complete,Passed=complete and not findings,Vulnerabilities=len(findings),SbomCompleted=sbom_ok,CompletedAtUtc=datetime.now(timezone.utc).isoformat())
finally:
    archive.unlink(missing_ok=True)
    save()
print(json.dumps({k:state[k] for k in ['Service','Complete','Passed','FullPhase10GatePassed']},indent=2))
if not state['Passed']:
    raise SystemExit('Candidate security gate failed; retained reports are authoritative')
