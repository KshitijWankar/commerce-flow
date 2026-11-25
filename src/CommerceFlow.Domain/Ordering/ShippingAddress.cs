using CommerceFlow.Domain.Common;

namespace CommerceFlow.Domain.Ordering;

// A purchase-time value snapshot. It has no reference to a mutable account address.
public sealed class ShippingAddress
{
    public string Recipient { get; private set; } = "";
    public string Line1 { get; private set; } = "";
    public string? Line2 { get; private set; }
    public string City { get; private set; } = "";
    public string Region { get; private set; } = "";
    public string PostalCode { get; private set; } = "";
    public string CountryCode { get; private set; } = "";

    private ShippingAddress() { }

    public ShippingAddress(string recipient, string line1, string? line2, string city,
        string region, string postalCode, string countryCode)
    {
        Recipient = Guard.Text(recipient, 200, nameof(recipient));
        Line1 = Guard.Text(line1, 200, nameof(line1));
        Line2 = string.IsNullOrWhiteSpace(line2) ? null : Guard.Text(line2, 200, nameof(line2));
        City = Guard.Text(city, 100, nameof(city));
        Region = Guard.Text(region, 100, nameof(region));
        PostalCode = Guard.Text(postalCode, 20, nameof(postalCode));
        CountryCode = Guard.Text(countryCode, 2, nameof(countryCode));
        if (CountryCode.Length != 2 || CountryCode.Any(c => c is < 'A' or > 'Z'))
            throw new ArgumentException("Use an uppercase two-letter country code.", nameof(countryCode));
    }

    internal ShippingAddress Copy() => new(Recipient, Line1, Line2, City, Region, PostalCode, CountryCode);
}

