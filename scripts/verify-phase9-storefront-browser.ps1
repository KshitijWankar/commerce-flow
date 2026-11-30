# Focused browser repair first, then the complete seven-case baseline. No full Phase9 run.
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
Push-Location $root
try{
    & ./tests/CommerceFlow.ScriptTests/BrowserFixtureAuthentication.Tests.ps1
    if(-not $?){throw 'Browser fixture authentication configuration checks failed.'}
    & node --test --test-concurrency=1 --test-reporter=tap tests/CommerceFlow.BrowserTests/commerce-browser-evidence.test.mjs
    if($LASTEXITCODE -ne 0){throw 'Browser evidence transport regressions failed.'}
    & ./scripts/verify-browser.ps1 -Phase 9 -CommerceSelection Administrator
    if(-not $?){throw 'Administrator/customer real browser case failed; inspect their new diagnostics before proceeding.'}
    & ./scripts/verify-browser.ps1 -Phase 9
    if(-not $?){throw 'Complete existing browser acceptance failed.'}
    Write-Output 'Administrator/customer case and complete existing browser acceptance passed. Phase9 full acceptance remains pending.'
}finally{Pop-Location}
