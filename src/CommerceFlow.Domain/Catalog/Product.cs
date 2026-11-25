using CommerceFlow.Domain.Common;

namespace CommerceFlow.Domain.Catalog;

public sealed class Product
{
    public Guid Id { get; private set; }
    public Guid CategoryId { get; private set; }
    public string Name { get; private set; } = "";
    public string Slug { get; private set; } = "";
    public string Description { get; private set; } = "";
    public bool IsDeleted { get; private set; }

    private Product() { }

    public Product(Guid id, Guid categoryId, string name, string slug, string description)
    {
        Id = Guard.Id(id, nameof(id));
        CategoryId = Guard.Id(categoryId, nameof(categoryId));
        Name = Guard.Text(name, 200, nameof(name));
        Slug = Guard.Slug(slug, nameof(slug));
        Description = Guard.Text(description, 4000, nameof(description));
    }

    public void Rename(string name) => Name = Guard.Text(name, 200, nameof(name));
    public void UpdateDetails(Guid categoryId, string name, string description)
    {
        var validCategory = Guard.Id(categoryId, nameof(categoryId));
        var validName = Guard.Text(name, 200, nameof(name));
        var validDescription = Guard.Text(description, 4000, nameof(description));
        CategoryId = validCategory;
        Name = validName;
        Description = validDescription;
    }

    public void Delete() => IsDeleted = true;
}


