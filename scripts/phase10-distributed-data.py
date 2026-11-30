"""Read-only SQL invariant checks / private original-message extraction in an owned lab."""
import argparse
import json
from pathlib import Path
import re
import shutil
import subprocess
import uuid

parser=argparse.ArgumentParser()
parser.add_argument('action',choices=['invariants','prepare-replay','diagnose-http'])
parser.add_argument('--restored',action='store_true')
args=parser.parse_args()
root=Path(__file__).resolve().parent.parent
lab=json.loads((root/'.local/phase10-distributed-current.json').read_text(encoding='utf-8-sig'))
project=lab['Project'];state=(root/lab['StateDirectory']).resolve()
if not re.fullmatch(r'commerceflow-acceptance-[a-f0-9]{32}',project) or lab['Profile']!='Distributed' or not state.is_relative_to(root/'.local'):
    raise SystemExit('Expected isolated owned Distributed lab')
if args.restored:
    restore=json.loads((root/'.local/phase10-distributed-restore-current.json').read_text(encoding='utf-8-sig'))
    if args.action!='invariants' or restore['SourceProject']!=project or restore['StateDirectory']!=lab['StateDirectory'] or not re.fullmatch(r'commerceflow-restore-[a-f0-9]{32}',restore['Project']):
        raise SystemExit('Expected matching owned restore checkpoint for read-only invariants')
    project=restore['Project']
container=project+'-sql-1'
info=json.loads(subprocess.check_output(['docker','inspect',container],text=True,timeout=30))[0]
if info['Config']['Labels'].get('com.docker.compose.project')!=project:
    raise SystemExit('SQL container owner mismatch')
databases={'ordering':'CommerceFlowDistributedDemo','inventory':'CommerceFlowInventoryDemo','payments':'CommerceFlowPaymentsDemo','notifications':'CommerceFlowNotificationsDemo'}

def sql(query):
    shell='export SQLCMDPASSWORD="$(cat /run/deployment/sa-password)" SSL_CERT_FILE=/run/deployment/trust/ca.crt; exec /opt/mssql-tools18/bin/sqlcmd -S sql -U sa -N -b -l 5 -y 0 -w 65535 -i /dev/stdin'
    call=subprocess.run(['docker','exec','-i',container,'/bin/sh','-c',shell],input='SET NOCOUNT ON;\n'+query+'\n',text=True,capture_output=True,timeout=60)
    if call.returncode:
        raise RuntimeError('Private SQL query failed; no SQL text/response emitted')
    text=''.join(call.stdout.splitlines()).strip()
    start=re.search(r'[\[{]',text)
    if not start:raise RuntimeError('No JSON result returned')
    return json.loads(text[start.start():])

run=uuid.uuid4().hex
output=root/'artifacts/phase10'/('distributed-data-'+run)
output.mkdir()
report={'Passed':False,'Action':args.action,'Project':project,'SecurityGate':'BLOCKED','SqlMutationsPerformed':False}
try:
    if args.action=='diagnose-http':
        candidates=sorted((root/'artifacts/phase10').glob('distributed-http-*/summary.json'),key=lambda p:p.stat().st_mtime,reverse=True)
        failed=json.loads(candidates[0].read_text())
        if failed['Project']!=project:raise RuntimeError('Diagnostic fixture belongs to another lab')
        order=failed['OrderId']
        if not re.fullmatch(r'[a-f0-9-]{36}',order):raise RuntimeError('Invalid generated order identity')
        report['PersistedSaga']=sql("SELECT Phase,DATEDIFF(second,CreatedAtUtc,ExpiresAtUtc) ReservationLifetimeSeconds FROM [CommerceFlowDistributedDemo].[ordering].[CheckoutSagas] WHERE Id='"+order+"' FOR JSON PATH")
        report['DiagnosticOnly']=True
        report['DiagnosticCompleted']=True
    else:
        metrics=sql('''SELECT
          (SELECT COUNT(*) FROM [CommerceFlowDistributedDemo].[ordering].[Orders]) Orders,
          (SELECT COUNT(*) FROM [CommerceFlowPaymentsDemo].[payments].[Payments] WHERE State=1) Captures,
          (SELECT COUNT(*) FROM [CommerceFlowPaymentsDemo].[payments].[Refunds]) Refunds,
          (SELECT COUNT(*) FROM [CommerceFlowPaymentsDemo].[payments].[Payments] p JOIN [CommerceFlowDistributedDemo].[ordering].[CheckoutSagas] s ON s.Id=p.OrderId WHERE p.State=1 AND p.Amount<>s.Amount) WrongCaptureAmounts,
          (SELECT COUNT(*) FROM [CommerceFlowPaymentsDemo].[payments].[Refunds] r JOIN [CommerceFlowPaymentsDemo].[payments].[Payments] p ON p.Id=r.PaymentId WHERE r.Amount<>p.Amount OR p.State<>1) WrongRefundAmounts,
          (SELECT COUNT(*) FROM (SELECT OrderId FROM [CommerceFlowPaymentsDemo].[payments].[Payments] GROUP BY OrderId HAVING COUNT(*)>1) x) DuplicatePayments,
          (SELECT COUNT(*) FROM (SELECT OrderId FROM [CommerceFlowPaymentsDemo].[payments].[Refunds] GROUP BY OrderId HAVING COUNT(*)>1) x) DuplicateRefunds,
          (SELECT COUNT(*) FROM (SELECT s.Id FROM [CommerceFlowInventoryDemo].[inventory].[Stock] s LEFT JOIN [CommerceFlowInventoryDemo].[inventory].[Movements] m ON m.InventoryItemId=s.Id GROUP BY s.Id,s.Available,s.Reserved,s.Sold HAVING s.Available<>COALESCE(SUM(m.AvailableDelta),0) OR s.Reserved<>COALESCE(SUM(m.ReservedDelta),0) OR s.Sold<>COALESCE(SUM(m.SoldDelta),0) OR s.Available<0 OR s.Reserved<0 OR s.Sold<0) x) WrongStockMovementSums,
          (SELECT COUNT(*) FROM [CommerceFlowNotificationsDemo].[notifications].[CommerceNotices]) CommerceNotices,
          (SELECT COUNT(*) FROM [CommerceFlowDistributedDemo].[messaging].[NotificationIntents] WHERE AcceptedAtUtc IS NULL) PendingNotificationIntents
          FOR JSON PATH,WITHOUT_ARRAY_WRAPPER''')
        if any(metrics[key]!=0 for key in ['WrongCaptureAmounts','WrongRefundAmounts','DuplicatePayments','DuplicateRefunds','WrongStockMovementSums','PendingNotificationIntents']):
            raise RuntimeError('Persisted financial or inventory invariant failed')
        if not all(metrics[key]>0 for key in ['Orders','Captures','Refunds','CommerceNotices']):
            raise RuntimeError('Populated financial and durable notification data required')
        report['Metrics']=metrics
        messaging={}
        for owner,database in databases.items():
            if owner=='notifications':continue
            messaging[owner]=sql(f'''SELECT
                (SELECT COUNT(*) FROM [{database}].[messaging].[Outbox] WHERE PublishedAtUtc IS NULL) Unpublished,
                (SELECT COUNT(*) FROM [{database}].[messaging].[Inbox] WHERE State<>'Completed') IncompleteInbox
                FOR JSON PATH,WITHOUT_ARRAY_WRAPPER''')
        report['Messaging']=messaging
        if any(values['Unpublished'] or values['IncompleteInbox'] for values in messaging.values()):
            raise RuntimeError('Messaging has not reached a completed durable checkpoint')
        if args.action=='prepare-replay':
            for owner in ['api','web','gateway','inventory','payments','notifications']:
                item=json.loads(subprocess.check_output(['docker','inspect',project+'-'+owner+'-1'],text=True,timeout=30))[0]
                if item['State']['Running']:raise RuntimeError('Quiesce every application before original-message extraction')
            messages=[]
            for owner,database in databases.items():
                if owner=='notifications':continue
                messages.extend(sql(f"SELECT TOP(30) Body FROM [{database}].[messaging].[Outbox] WHERE PublishedAtUtc IS NOT NULL AND Body<>'' ORDER BY CreatedAtUtc FOR JSON PATH"))
            if not messages:raise RuntimeError('No published original messages available')
            private=state/('replay-'+run);private.mkdir()
            (private/'messages.json').write_text(json.dumps(messages))
            (private/'run-id').write_text(run)
            shutil.copyfile(state/'trust/ca.crt',private/'ca.crt')
            shutil.copyfile(state/'operator/broker-uri',private/'broker-uri')
            report.update(PreparedOriginalMessages=len(messages),PrivateInputs=str(private),RunId=run)
            (root/'.local/phase10-replay-current.json').write_text(json.dumps({'PrivateInputs':str(private),'RunId':run,'Project':project,'SourceReport':str(output/'summary.json')}))
        report['Passed']=True
except Exception as error:
    report['FailureType']=type(error).__name__
    raise SystemExit('Owned SQL verification did not pass ('+type(error).__name__+'); private details omitted')
finally:
    (output/'summary.json').write_text(json.dumps(report,indent=2))
print(json.dumps(report,indent=2))
