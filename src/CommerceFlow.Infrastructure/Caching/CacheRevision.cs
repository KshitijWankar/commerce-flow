using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.Infrastructure.Caching;

// SQL owns this generation; Redis eviction/restart cannot revive older data.
public sealed class CacheRevision
{
    public int Id { get; set; }
    public long Generation { get; set; }
    public static void Configure(ModelBuilder model)
    {
        var row = model.Entity<CacheRevision>();
        row.ToTable("CacheRevision", "catalog", t => t.HasCheckConstraint("CK_CacheRevision", "[Id]=1 AND [Generation]>=0"));
        row.HasKey(x => x.Id);
        row.Property(x => x.Id).ValueGeneratedNever();
        row.HasData(new CacheRevision { Id = 1, Generation = 0 });
    }
}
