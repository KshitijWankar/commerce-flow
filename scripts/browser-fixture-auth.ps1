# Ephemeral fixture credentials only. Never print scopes or signing material.
function Enter-BrowserFixtureJwt {
    $previous=@{}
    foreach($name in @('Jwt__SigningKey','Jwt__Issuer','Jwt__Audience')){$previous[$name]=[Environment]::GetEnvironmentVariable($name)}
    [byte[]]$bytes=New-Object byte[] 32
    $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
    try{
        $rng.GetBytes($bytes)
        [Environment]::SetEnvironmentVariable('Jwt__SigningKey',[Convert]::ToBase64String($bytes))
        [Environment]::SetEnvironmentVariable('Jwt__Issuer','CommerceFlow')
        [Environment]::SetEnvironmentVariable('Jwt__Audience','CommerceFlow.ApiClients')
        return $previous
    }catch{
        Exit-BrowserFixtureJwt -Previous $previous
        throw
    }finally{$rng.Dispose();[Array]::Clear($bytes,0,$bytes.Length)}
}
function Exit-BrowserFixtureJwt([hashtable]$Previous) {
    foreach($name in @('Jwt__SigningKey','Jwt__Issuer','Jwt__Audience')){[Environment]::SetEnvironmentVariable($name,$Previous[$name])}
}
