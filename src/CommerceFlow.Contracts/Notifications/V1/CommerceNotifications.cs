namespace CommerceFlow.Contracts.Notifications.V1;

// Minimal durable facts. No addresses, payment amounts, tokens or free-text reasons.
public sealed record CommerceNotice(Guid Id, Guid RecipientId, Guid ResourceId, string Kind,
    string State, DateTimeOffset OccurredAtUtc, string Audience = "customer")
{
    public void Validate()
    {
        if (Id == Guid.Empty || ResourceId == Guid.Empty || OccurredAtUtc.Offset != TimeSpan.Zero ||
            Audience is not ("customer" or "administrator") ||
            (Audience == "customer" && RecipientId == Guid.Empty) ||
            (Audience == "administrator" && RecipientId != Guid.Empty) ||
            !(Kind == "OrderStatus" && Audience == "customer" &&
              State is "Confirmed" or "Processing" or "Shipped" or "Delivered" or "Cancelled" or "Failed" or "Refunded" ||
              Kind == "LowStock" && Audience == "administrator" && State == "Low"))
            throw new ArgumentException("Invalid commerce notification fact.");
    }
}
public sealed record CommerceNoticeView(Guid Id, Guid ResourceId, string Kind, string State,
    DateTimeOffset OccurredAtUtc, DateTimeOffset? ReadAtUtc);
public sealed record CommerceNoticePage(IReadOnlyList<CommerceNoticeView> Items, int Unread, int Page, int PageSize);
public sealed record NotificationHint(Guid RecipientId, string Audience);
public static class CommerceNoticeProtocol
{
    public const string SubmitScope = "commerce-notice.submit";
    public const string ReadScope = "commerce-notice.read";
    public const string ManageScope="commerce-notice.manage";
    public const string HintScope = "commerce-notice.hint";
    public const string HintAudience = "CommerceFlow.Web.Notifications";
}

public sealed record ReplayCommerceNotice(Guid ActorId,string Version,string Reason);
