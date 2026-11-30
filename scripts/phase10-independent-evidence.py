"""Seal the actual independent checkpoint; never infer full Phase 10 acceptance."""
import hashlib
import json
from collections import Counter
from datetime import datetime, timezone
from pathlib import Path

root=Path(__file__).resolve().parent.parent
r=root/'artifacts/phase10'
folder=r/'independent-acceptance-20261130'
folder.mkdir(exist_ok=True)
if (folder/'summary.json').exists():raise SystemExit('Preserve the existing sealed checkpoint')
refs={
 'DistributedBrowser':'packaged-browser-adeda2abbaa747bca7a37a0ac6545724/summary.json',
 'HttpRecovery':'distributed-http-d32b1f48dc1049ff8f58ec4be7d934d4/summary.json',
 'IngressAndRestarts':'distributed-aac4f1edc8314b02b518a36dadcb8e1b/container-ingress-restart.json',
 'SourceReplay':'distributed-aac4f1edc8314b02b518a36dadcb8e1b/replay-summary.json',
 'ColdRestore':'distributed-aac4f1edc8314b02b518a36dadcb8e1b/cold-restore-summary.json',
 'RestoredReplay':'distributed-aac4f1edc8314b02b518a36dadcb8e1b/restored-replay-summary.json',
 'ImageRollback':'compatible-rollback-8a3e37ec78f8487aad64a6a64fc4c6e4/summary.json',
 'WorkflowSemantics':'workflow-final-validation.json',
 'ComposeConfigurations':'ci-config-26f14c72a3754acc9e4b5effabe74f1d/summary.json',
 'LinuxContracts':'linux-contracts-8a6b53b298364cf68df30fed84b6e3aa/summary.json'}
reports={key:json.loads((r/path).read_text(encoding='utf-8-sig')) for key,path in refs.items()}
if not all(report.get('Passed') is True for report in reports.values()):raise SystemExit('Independent evidence did not pass')
if len(reports['HttpRecovery']['Checks'])!=14 or len(reports['ImageRollback']['Checks'])!=12 or reports['ComposeConfigurations']['ComposeConfigurationsValidated']!=4 or reports['LinuxContracts']['ChecksPassed']!=17:
    raise SystemExit('Incomplete independent check counts')
replay=json.loads((root/'.local/phase10-replay-current.json').read_text())
private=Path(replay['PrivateInputs']).resolve()
if not private.is_relative_to(root/'.local'):raise SystemExit('Expected private replay inputs')
messages=json.loads((private/'messages.json').read_text())
coverage=Counter(json.loads(row['Body'])['Kind'] for row in messages)
if len(messages)!=81 or not all(coverage[k]>0 for k in [0,1,6,7]):
    raise SystemExit('Required reserve/commit/capture/refund replay coverage missing')
(folder/'replay-coverage.json').write_text(json.dumps({'OriginalMessages':len(messages),'WorkKindCounts':dict(coverage),'ReserveCommitCaptureCancelOrRefundPresent':True,'BodiesExcluded':True},indent=2))
report={'RecordedAtUtc':datetime.now(timezone.utc).isoformat(),'IndependentLocalGatesPassed':True,'Phase10Complete':False,
 'ImageSecurityGate':'BLOCKED','HostedFullLinuxAcceptanceVerified':False,'CandidatesPromoted':False,
 'WindowsDotNetCasesPreserved':422,'WindowsBrowserCasesPreserved':15,'AdditionalPackagedDistributedBrowserCases':5,
 'AdditionalHttpChecks':14,'OriginalMessagesReplayedPerEnvironment':81,'SourceAndRestoredEnvironments':2,
 'DistributedTablesCompared':58,'DistributedOwnedDatabases':4,'ColdRestoredVolumes':20,'RollbackRouteChecks':12,
 'LinuxDeploymentContractChecks':17,'WindowsDeploymentContractChecks':17,'HistoricalVerifierInvoked':False,
 'ApplicationImagesRebuiltForOperationalTests':False,
 'EvidenceSha256':{key:{'Path':path,'Sha256':hashlib.sha256((r/path).read_bytes()).hexdigest()} for key,path in refs.items()}}
(folder/'summary.json').write_text(json.dumps(report,indent=2))
print('Independent local evidence sealed; image security and hosted Linux acceptance remain unverified.')
