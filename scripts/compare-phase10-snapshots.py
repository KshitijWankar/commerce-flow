"""Compare quiesced source/restored SQL without exporting private database rows."""
import argparse
import json
import re
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument('source', type=Path)
parser.add_argument('restored', type=Path)
parser.add_argument('--output', type=Path, required=True)
args = parser.parse_args()
source = json.loads(args.source.read_text(encoding='utf-8-sig'))
restored = json.loads(args.restored.read_text(encoding='utf-8-sig'))
if source.get('Profile') not in ['Atomic', 'Distributed'] or not re.fullmatch(r'[a-f0-9]{32}', source.get('DeploymentId', '')):
    raise SystemExit('Invalid snapshot profile/identity')
expected = {'atomic', 'notifications'} if source['Profile'] == 'Atomic' else {'ordering', 'inventory', 'payments', 'notifications'}
for snapshot in [source, restored]:
    if {owner['Name'] for owner in snapshot['Owners']} != expected or len(snapshot['Owners']) != len(expected):
        raise SystemExit('Owned database snapshot coverage is incomplete')
    for owner in snapshot['Owners']:
        if not owner['Tables']: raise SystemExit('Empty table coverage')
        identities = [(table['Schema'], table['Name']) for table in owner['Tables']]
        if len(set(identities)) != len(identities): raise SystemExit('Duplicate table identity')
        if any(not re.fullmatch(r'[A-F0-9]{64}', table['HmacSha256']) or table['Rows'] < 0 for table in owner['Tables']):
            raise SystemExit('Invalid table digest/count')
tables = [table for owner in source['Owners'] for table in owner['Tables']]
for name in ['Orders', 'Payments', 'Refunds']:
    if not any(table['Name'] == name and table['Rows'] > 0 for table in tables):
        raise SystemExit('Populate real simulated orders, captures and refunds before claiming a financial restore rehearsal')
if not any('Movement' in table['Name'] and table['Rows'] > 0 for table in tables):
    raise SystemExit('Populated stock movement evidence is required')
if not any(table['Name'] == 'CommerceNotices' and table['Rows'] > 0 for table in tables):
    raise SystemExit('Populated durable notification evidence is required')
if source != restored:
    raise SystemExit('Source and restored SQL rows differ; admission must stay stopped')
args.output.parent.mkdir(parents=True, exist_ok=True)
args.output.write_text(json.dumps({'Passed': True, 'Profile': source['Profile'], 'OwnedDatabases': len(expected), 'TablesCompared': len(tables), 'ExactRowContentHmacMatched': True, 'PopulatedFinancialAndNotificationData': True, 'PostResumeReplayVerified': False}, indent=2))
