param([ValidateSet('5','6','7','8','9')][string]$Phase='5',[ValidateSet('All','Affected','Administrator')][string]$CommerceSelection='All')
. (Join-Path $PSScriptRoot 'browser-storefront-fixture.ps1')
Invoke-CommerceStorefrontBrowserFixture -Phase $Phase -CommerceSelection $CommerceSelection
