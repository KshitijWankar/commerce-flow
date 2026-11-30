namespace CommerceFlow.Contracts.Monitoring;
public sealed record CapabilitySnapshot(DateTimeOffset CheckedAtUtc,bool SqlReady,bool DurableAcceptance,
    string Processing,string Cache,string Notifications,int PendingMessages,int QuarantinedMessages,int FailedNotificationIntents,double? OldestPendingSeconds);
public sealed record FailedNoticeIntent(Guid Id,string Kind,string State,int Attempts,string Version);
public sealed record ReplayNoticeIntent(string Version,string Reason);
