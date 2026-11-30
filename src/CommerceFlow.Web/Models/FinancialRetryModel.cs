namespace CommerceFlow.Web.Models;

// Created by the authorized controller after validating the original typed command.
// No access token or authoritative price/owner is placed in the form.
public sealed record FinancialRetryModel(Guid OrderId,string Action,string IdempotencyKey,
    string? Outcome,bool Settle,bool Refund,string? Reason,string Message);
