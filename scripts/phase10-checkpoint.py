"""Seal/reuse actual .NET evidence only while its source, binaries and settings match."""
import hashlib
import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path
from datetime import datetime, timezone

root = Path(__file__).resolve().parent.parent
action, directory = sys.argv[1:]
run = Path(directory).resolve()
if not run.is_relative_to(root / 'artifacts' / 'phase10'):
    raise SystemExit('Expected owned Phase 10 evidence')

def fingerprint():
    files = {root / name for name in ['Directory.Build.props', 'global.json', 'tests/phase10-sequential.runsettings']}
    for folder in ['src', 'tests', 'tools']:
        for path in (root / folder).rglob('*'):
            relative = path.relative_to(root)
            if not path.is_file() or any(part in {'obj', 'node_modules'} for part in relative.parts):
                continue
            if 'bin' in relative.parts:
                if path.name.startswith('CommerceFlow.') and path.suffix == '.dll' or path.name.endswith(('.deps.json', '.runtimeconfig.json')):
                    files.add(path)
            elif path.suffix in {'.cs', '.csproj', '.props', '.targets', '.cshtml', '.razor', '.resx'} or path.name in {'appsettings.json','appsettings.Development.json','xunit.runner.json'}:
                files.add(path)
    digest = hashlib.sha256()
    for path in sorted(files):
        digest.update(path.relative_to(root).as_posix().encode())
        digest.update(hashlib.sha256(path.read_bytes()).digest())
    return digest.hexdigest()

def validate_results():
    cases = []
    ns = {'t': 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
    for path in (run / 'test-results').glob('*.trx'):
        tree = ET.parse(path)
        rows = tree.findall('t:Results/t:UnitTestResult', ns)
        counts = tree.find('t:ResultSummary/t:Counters', ns)
        if counts is None or int(counts.get('total')) != len(rows) or int(counts.get('passed')) != len(rows):
            raise SystemExit('Incomplete/failing TRX counters')
        cases.extend((row.get('testName'), row.get('outcome')) for row in rows)
    names = {name for name, outcome in cases if outcome == 'Passed'}
    baseline = json.loads((root / 'docs/phase10/baseline-test-identities.json').read_text(encoding='utf-8-sig'))['DotNetCases']
    if len(baseline) != 411 or len(cases) != 422 or len(names) != 422 or not set(baseline).issubset(names):
        raise SystemExit('Require all 422 unique passing identities including all 411 accepted cases')
    summary = json.loads((run / 'summary.json').read_text(encoding='utf-8-sig'))
    if summary.get('DotNetPassed') is not True or summary.get('CleanupStoppedOwnedProjects') is not True:
        raise SystemExit('Completed .NET stage and owned shutdown are required')

validate_results()
proof = run / 'dotnet-checkpoint.json'
if action == 'seal':
    record = {'Passed': True, 'CasesPassed': 422, 'AcceptedIdentities': 411, 'Fingerprint': fingerprint(), 'ReportDirectory': str(run), 'CreatedAtUtc': datetime.now(timezone.utc).isoformat()}
    proof.write_text(json.dumps(record, indent=2))
    (root / 'artifacts/phase10/windows-dotnet-latest.json').write_text(json.dumps(record, indent=2))
elif action == 'check':
    record = json.loads(proof.read_text())
    if record.get('Passed') is not True or record.get('Fingerprint') != fingerprint():
        raise SystemExit('Source/binaries/settings changed; do not reuse this checkpoint')
else:
    raise SystemExit('Expected seal or check')
print('Actual 422-case checkpoint validated; source/binaries/settings match.')
