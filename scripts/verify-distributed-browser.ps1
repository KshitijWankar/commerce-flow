param([ValidateSet('8','9')][string]$Phase='8')
. (Join-Path $PSScriptRoot 'browser-distributed-fixture.ps1')
Invoke-CommerceDistributedBrowserFixture -Phase $Phase
