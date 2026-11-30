namespace CommerceFlow.BrokerTests;

internal static class FixtureEvidence
{
    public static string WorkerDirectory(string repository,string directory)
    {
        var root=Path.GetFullPath(repository);var target=Path.GetFullPath(directory);
        var relative=Path.GetRelativePath(root,target).Replace('\\','/');
        if(!System.Text.RegularExpressions.Regex.IsMatch(relative,"^artifacts/(phase[89]/acceptance-|phase10/(windows-acceptance-|linux-))[a-f0-9]{32}/worker-logs$"))
            throw new InvalidOperationException("Unsafe broker fixture evidence directory.");
        var current=root;
        foreach(var segment in relative.Split('/'))
        {
            current=Path.Combine(current,segment);
            if(Directory.Exists(current)&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidOperationException("Broker evidence cannot traverse a filesystem link.");
        }
        return target;
    }
}
