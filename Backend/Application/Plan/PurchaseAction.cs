namespace PhotonBypass.Application.Plan;

/// <summary>
/// The routing part of a plan invoice's <c>Action</c> column (Docs/29). The
/// limits of the purchase live on the invoice quote; the
/// <c>Legacy*</c> tokens are read only from invoices issued before the quote
/// snapshot existed.
/// </summary>
public sealed record PurchaseAction(string Target, string? Owner, int? RealmId, bool IsNewAccount)
{
    public byte? LegacyUsers { get; init; }

    public short? LegacyDays { get; init; }

    public int? LegacyGigabytes { get; init; }
}
