using System.Xml.Linq;
namespace CommerceFlow.UnitTests;
public class ArchitectureTests
{
    [Fact]
    public void Core_projects_have_only_permitted_dependencies()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "CommerceFlow.sln")))
            root = root.Parent;
        Assert.NotNull(root);
        var allowed = new Dictionary<string, string[]>
        {
            ["Domain"] = [], ["Application"] = ["CommerceFlow.Domain", "CommerceFlow.Contracts"],
            ["Infrastructure"] = ["CommerceFlow.Application", "CommerceFlow.Messaging"], ["Contracts"] = [],
            // Approved Phase 8 infrastructure adapter: no business host/database dependency.
            ["Messaging"] = ["CommerceFlow.Contracts"],
            ["Web"] = ["CommerceFlow.Contracts", "CommerceFlow.ServiceDefaults"],
            ["ServiceDefaults"] = []
        };
        foreach (var (layer, dependencies) in allowed)
        {
            var project = XDocument.Load(Path.Combine(root.FullName, "src",
                $"CommerceFlow.{layer}", $"CommerceFlow.{layer}.csproj"));
            var actual = project.Descendants("ProjectReference").Select(reference =>
                Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value));
            Assert.All(actual, name => Assert.Contains(name, dependencies));
            if (layer is "Domain" or "Contracts")
                Assert.Empty(project.Descendants("PackageReference"));
        }
    }
}


