using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CommerceFlow.Infrastructure.Persistence;

public sealed class CommerceFlowDbContextFactory : IDesignTimeDbContextFactory<CommerceFlowDbContext>
{
    public CommerceFlowDbContext CreateDbContext(string[] args)
    {
        // Windows authentication: no password or token is embedded in source.
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__CommerceFlow")
            ?? @"Server=(localdb)\MSSQLLocalDB;Database=CommerceFlow;Integrated Security=true;Encrypt=true;TrustServerCertificate=true";
        return new CommerceFlowDbContext(new DbContextOptionsBuilder<CommerceFlowDbContext>()
            .UseSqlServer(connection).Options);
    }
}

