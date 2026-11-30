# Namespace-aware TRX evidence. An empty report is zero results, not @($null).
function Read-P9Cases([string]$Directory) {
    $cases=New-Object 'System.Collections.Generic.List[object]'
    foreach($file in Get-ChildItem -LiteralPath $Directory -Filter *.trx){
        $settings=New-Object System.Xml.XmlReaderSettings
        $settings.DtdProcessing=[System.Xml.DtdProcessing]::Prohibit
        $settings.XmlResolver=$null
        $reader=[System.Xml.XmlReader]::Create($file.FullName,$settings)
        $trx=New-Object System.Xml.XmlDocument;$trx.XmlResolver=$null
        try{$trx.Load($reader)}finally{$reader.Dispose()}
        $namespace=New-Object System.Xml.XmlNamespaceManager($trx.NameTable)
        $namespace.AddNamespace('t','http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
        $nodes=$trx.SelectNodes('/t:TestRun/t:Results/t:UnitTestResult',$namespace)
        $counters=$trx.SelectSingleNode('/t:TestRun/t:ResultSummary/t:Counters',$namespace)
        if($null -eq $counters -or [int]$counters.GetAttribute('total') -ne $nodes.Count){
            throw ('TRX total/result mismatch or missing counters: '+$file.Name)
        }
        $passed=@($nodes|Where-Object {$_.GetAttribute('outcome') -ceq 'Passed'}).Count
        $failed=@($nodes|Where-Object {$_.GetAttribute('outcome') -ceq 'Failed'}).Count
        if([int]$counters.GetAttribute('passed') -ne $passed -or [int]$counters.GetAttribute('failed') -ne $failed){
            throw ('TRX outcome/counter mismatch: '+$file.Name)
        }
        foreach($node in $nodes){
            if(-not $node.HasAttribute('testName') -or -not $node.HasAttribute('outcome')){throw ('Incomplete TRX result: '+$file.Name)}
            $cases.Add($node)
        }
    }
    return $cases.ToArray()
}
function Assert-P9FocusedCases([object[]]$Cases) {
    $nonPassed=@($Cases|Where-Object {$null -eq $_ -or $_.outcome -cne 'Passed'}).Count
    $names=New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    foreach($case in $Cases){if($null -ne $case -and -not [string]::IsNullOrWhiteSpace($case.testName)){[void]$names.Add($case.testName)}}
    if($Cases.Count -ne 47 -or $nonPassed -ne 0 -or $names.Count -ne 47){
        throw ('All 47 focused repair cases must pass without skips. Parsed='+$Cases.Count+'; NonPassed='+$nonPassed+'; UniqueIdentities='+$names.Count)
    }
}
