using CommerceFlow.Domain.Common;

namespace CommerceFlow.Domain.Catalog;

public sealed class Category
{
    public Guid Id { get; private set; }
    public string Name { get; private set; } = "";
    public string Slug { get; private set; } = "";

    private Category() { }

    public Category(Guid id, string name, string slug)
    {
        Id = Guard.Id(id, nameof(id));
        Name = Guard.Text(name, 100, nameof(name));
        Slug = Guard.Slug(slug, nameof(slug));
    }
    public void Rename(string name) => Name = Guard.Text(name, 100, nameof(name));
}


