"""Bind a passed unit/integration stage to its unchanged inputs for a broker-only resume."""
import hashlib
import json
import sys
import os
import xml.etree.ElementTree as ET
from pathlib import Path

root = Path(__file__).resolve().parent.parent
action, directory, stage = sys.argv[1:]
if stage not in {'unit','integration'} or action not in {'record','check'}:
    raise SystemExit('Expected record/check <run> unit/integration')
run = Path(directory).resolve()
if not run.is_relative_to(root / 'artifacts/phase10'):
    raise SystemExit('Expected an owned Phase 10 run')
project = 'CommerceFlow.UnitTests' if stage == 'unit' else 'CommerceFlow.IntegrationTests'
expected = 122 if stage == 'unit' else 269
trx = run / 'test-results' / (stage + '.trx')
ns = {'t':'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
tree = ET.parse(trx)
rows = tree.findall('t:Results/t:UnitTestResult', ns)
counter = tree.find('t:ResultSummary/t:Counters', ns)
if len(rows) != expected or counter is None or int(counter.get('passed')) != expected or any(row.get('outcome') != 'Passed' for row in rows) or len({row.get('testName') for row in rows}) != expected:
    raise SystemExit('Only a fully passing unchanged assembly stage can be resumed')
files = {root / 'Directory.Build.props', root / 'global.json', root / 'tests/phase10-sequential.runsettings'}
for base in [root / 'src', root / 'tools', root / 'tests' / project]:
    for directory, folders, names in os.walk(base):
        folders[:] = [name for name in folders if name not in {'bin','obj','node_modules'}]
        for name in names:
            path = Path(directory) / name
            if path.suffix in {'.cs','.csproj','.props','.targets','.cshtml','.json'}:
                files.add(path)
for path in (root / 'tests' / project / 'bin/Debug/net10.0').glob('*'):
    if path.is_file() and path.suffix in {'.dll','.json'}:
        files.add(path)
digest = hashlib.sha256()
for path in sorted(files):
    digest.update(path.relative_to(root).as_posix().encode())
    digest.update(hashlib.sha256(path.read_bytes()).digest())
record = {'Passed':True,'Stage':stage,'Cases':expected,'InputsSha256':digest.hexdigest(),'TrxSha256':hashlib.sha256(trx.read_bytes()).hexdigest(),'SourceRun':str(run)}
proof = run / (stage + '-inputs.json')
if action == 'record':
    if proof.exists():
        raise SystemExit('Do not overwrite existing execution provenance')
    proof.write_text(json.dumps(record,indent=2))
elif json.loads(proof.read_text()) != record:
    raise SystemExit('Stage inputs/results changed; it cannot be reused')
print(stage + ': ' + str(expected) + ' passing identities and input fingerprint verified')
