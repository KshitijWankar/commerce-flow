"""Run focused deployment guards in Linux, without SQL, browsers or a Docker socket."""
import json
from pathlib import Path
import re
import subprocess
import uuid

root=Path(__file__).resolve().parent.parent
run=uuid.uuid4().hex
output=root/'artifacts/phase10'/('linux-contracts-'+run);output.mkdir()
pin=json.loads((root/'infra/compose/images.json').read_text(encoding='utf-8-sig'))['Images']['dotnetSdk']
if not re.fullmatch(r'mcr.microsoft.com/dotnet/sdk:10\.[a-z0-9.-]+@sha256:[a-f0-9]{64}',pin):
    raise SystemExit('Expected the reviewed immutable .NET 10 SDK image')
report=dict(Passed=False,Scope='LinuxDeploymentSafetyContracts',HostedExecutionVerified=False,
            FullLinuxBaselineVerified=False,ImageSecurityGate='BLOCKED',ApplicationImagesRebuilt=False)
try:
    present=subprocess.run(['docker','image','inspect',pin],capture_output=True,text=True)
    if present.returncode:
        subprocess.run(['docker','pull','--quiet',pin],check=True,timeout=600)
    image=json.loads(subprocess.check_output(['docker','image','inspect',pin],text=True))[0]
    report.update(SdkImage=pin,ImageId=image['Id'],Network='none',DockerSocketMounted=False)
    command=['docker','run','--rm','--name','commerceflow-linux-contracts-'+run,'--label','com.commerceflow.fixture='+run,
             '--network','none','--read-only','--user','1654:1654','--cap-drop','ALL','--security-opt','no-new-privileges:true',
             '--cpus','1','--memory','384m','--tmpfs','/tmp:uid=1654,gid=1654,mode=0700',
             '--env','HOME=/tmp','--env','DOTNET_CLI_HOME=/tmp','--env','DOTNET_CLI_TELEMETRY_OPTOUT=1',
             '--workdir','/source']
    for source,target in [('scripts','scripts'),('tests/CommerceFlow.ScriptTests','tests/CommerceFlow.ScriptTests'),('infra/compose','infra/compose')]:
        command+=['--mount',f'type=bind,source={root/source},target=/source/{target},readonly']
    script='''$ErrorActionPreference='Stop'; $global:CF_DockerCalls=0;
function global:docker { $global:CF_DockerCalls++; throw 'Docker invocation forbidden in guard contracts' }
& /source/tests/CommerceFlow.ScriptTests/Phase10.Tests.ps1
if($global:CF_DockerCalls -ne 0){throw 'A guard reached Docker instead of refusing the operation'}
Write-Output ('CF_LINUX_METADATA='+(@{PowerShell=$PSVersionTable.PSVersion.ToString();Runtime=[Runtime.InteropServices.RuntimeInformation]::FrameworkDescription;Platform=[Runtime.InteropServices.RuntimeInformation]::OSDescription;DockerCalls=$global:CF_DockerCalls}|ConvertTo-Json -Compress))
'''
    call=subprocess.run(command+[pin,'pwsh','-NoLogo','-NoProfile','-Command',script],text=True,capture_output=True,timeout=180)
    (output/'stdout.log').write_text(call.stdout)
    (output/'stderr.log').write_text(call.stderr)
    match=re.search(r'^CF_LINUX_METADATA=(.+)$',call.stdout,re.M)
    report['Passed']=call.returncode==0 and '17 Phase 10 deployment safety checks passed' in call.stdout and match is not None
    if match:report['RuntimeMetadata']=json.loads(match[1])
    report['ChecksPassed']=17 if report['Passed'] else 0
finally:
    (output/'summary.json').write_text(json.dumps(report,indent=2))
print(json.dumps(report,indent=2))
if not report['Passed']:raise SystemExit('Linux deployment contracts did not pass')
