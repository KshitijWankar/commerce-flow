#requires -Version 5.1
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$RunDirectory)
$ErrorActionPreference='Stop'
if($env:NODE_TLS_REJECT_UNAUTHORIZED -eq '0'){throw 'Global Node TLS validation bypass is not allowed.'}
$root=Split-Path $PSScriptRoot -Parent
$run=[IO.Path]::GetFullPath((Join-Path $root $RunDirectory))
if(-not $run.StartsWith((Join-Path $root 'artifacts/phase10')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Browser evidence must stay in the Phase 10 workspace.'}
. (Join-Path $PSScriptRoot 'browser-storefront-fixture.ps1')
. (Join-Path $PSScriptRoot 'browser-distributed-fixture.ps1')
. (Join-Path $PSScriptRoot 'browser-operations-fixture.ps1')
Push-Location $root
$passed=$false
try{
    New-Item -ItemType Directory -Force $run|Out-Null
    # The accepted assertions and fixture lifecycle are shared functions. No
    # historical verification entry point or previous-phase suite is invoked.
    Invoke-CommerceStorefrontBrowserFixture -Phase 9 -EvidencePhase 10
    Invoke-CommerceDistributedBrowserFixture -Phase 9 -EvidencePhase 10
    Invoke-CommerceOperationsBrowserFixture -EvidencePhase 10
    & python scripts/phase10-evidence.py browser $run
    if($LASTEXITCODE -ne 0){throw 'All fifteen accepted browser identities must pass exactly once.'}
    $passed=$true
}finally{
    $summary=@{Passed=$passed;Phase10Complete=$false;RequiredBrowserIdentities=15;ReportDirectory=$run;CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')}
    $summary|ConvertTo-Json|Set-Content (Join-Path $run 'summary.json') -Encoding UTF8
    if($passed){$summary|ConvertTo-Json|Set-Content artifacts/phase10/browser-acceptance-latest.json -Encoding UTF8}
    Pop-Location
}
