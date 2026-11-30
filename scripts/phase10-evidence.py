"""Accept browser evidence only from the three just-produced suites, never raw traces."""
import json
import re
import sys
from collections import Counter
from pathlib import Path
from datetime import datetime, timezone

if sys.argv[1] != 'browser':
    raise SystemExit('Expected browser <current-run-directory>')
run = Path(sys.argv[2]).resolve()
baseline = json.loads(Path('docs/phase10/baseline-test-identities.json').read_text(encoding='utf-8-sig'))
observed = []
for kind in ['browser', 'distributed-browser', 'feature-browser']:
    pointer = json.loads(Path(f'artifacts/phase10/{kind}-latest.json').read_text(encoding='utf-8-sig'))
    if pointer.get('Passed') is not True:
        raise SystemExit('Browser suite did not pass')
    completed = datetime.fromisoformat(pointer['CompletedAtUtc'].replace('Z', '+00:00'))
    if completed.timestamp() < run.stat().st_mtime - 1:
        raise SystemExit('Stale browser evidence')
    report = Path(pointer['ReportDirectory'])
    if kind == 'browser':
        for filename in ['browser-verification.json', 'remote-browser-verification.json']:
            result = json.loads((report / filename).read_text(encoding='utf-8-sig'))
            if result.get('Passed') is not True: raise SystemExit('Browser report failed')
            observed.extend(result['Cases'])
        observed.extend(re.findall(r'^# Subtest: (.+)$', (report / 'variant-tests.tap').read_text(encoding='utf-8-sig'), re.M))
    else:
        names = ['distributed-browser-representative.tap', 'distributed-browser-remaining.tap'] if kind == 'distributed-browser' else ['feature-browser.tap']
        for name in names:
            tap = (report / name).read_text(encoding='utf-8-sig')
            if not re.search(r'^# fail 0\s*$', tap, re.M) or not re.search(r'^# skipped 0\s*$', tap, re.M):
                raise SystemExit('Incomplete browser TAP')
            observed.extend(re.findall(r'^# Subtest: (.+)\r?$', tap, re.M))
counts = Counter(x.strip() for x in observed)
if len(baseline['BrowserCases']) != 15 or len(observed) != 15 or len(counts) != 15 or any(counts[name] != 1 for name in baseline['BrowserCases']):
    raise SystemExit('Accepted browser identity missing or duplicated')
(run / 'browser-summary.json').write_text(json.dumps({'Passed': True, 'AcceptedIdentities': 15, 'CompletedAtUtc': datetime.now(timezone.utc).isoformat()}, indent=2))
