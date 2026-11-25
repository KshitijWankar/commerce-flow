namespace CommerceFlow.Domain.Common;

internal static class Guard
{
    public static Guid Id(Guid value, string name) =>
        value != Guid.Empty ? value : throw new ArgumentException("Identifier must not be empty.", name);

    public static string Text(string value, int maxLength, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed :
            throw new ArgumentException($"Maximum length is {maxLength}.", name);
    }

    public static string Slug(string value, string name)
    {
        var slug = Text(value, 160, name);
        if (slug.StartsWith('-') || slug.EndsWith('-') || slug.Contains("--") ||
            slug.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')))
            throw new ArgumentException("Use lowercase letters, digits and single separating hyphens.", name);
        return slug;
    }

    public static DateTimeOffset Utc(DateTimeOffset value, string name) =>
        value.Offset == TimeSpan.Zero ? value :
            throw new ArgumentException("Timestamp must use UTC.", name);

    public static decimal Price(decimal value, string name) =>
        value >= 0 && value <= 9999999999999999.99m && decimal.Round(value, 2) == value
            ? value : throw new ArgumentOutOfRangeException(name, "Use a nonnegative decimal(18,2) amount.");
}


