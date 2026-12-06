using PhotonBypass.Domain;
using PhotonBypass.Domain.Account.Entity;

namespace PhotonBypass.Application.Plan;

/// <summary>
/// The limits a settled purchase writes on its renewal. A null axis is unlimited.
/// </summary>
public readonly record struct PurchaseLimits(byte? Users, short? Days, long? TrafficBytes, int? Bandwidth, int? Burst,
    bool StartsOnFirstAuth = false, short? ActivationDeadlineDays = null)
{
    /// <summary>
    /// The invoice quote is the only source for an invoice that carries one
    /// (Docs/29): the limits were fixed when the invoice was issued and are
    /// never computed again at settlement. Invoices from before the quote
    /// snapshot (<see cref="InvoiceEntity.PlanId"/> null) still read their
    /// limits from the action's legacy tokens, and both must be complete.
    /// The legacy action has no burst token (Docs/37 D1) and no first-auth
    /// token (Docs/39 D3): pre-quote invoices settle without either.
    /// </summary>
    public static PurchaseLimits From(InvoiceEntity invoice, PurchaseAction action)
    {
        if (invoice.PlanId != null)
        {
            return new PurchaseLimits(invoice.QuoteUsers, invoice.QuoteDays, invoice.QuoteTraffic,
                invoice.QuoteBandwidth, invoice.QuoteBandwidthBurst,
                invoice.QuoteStartsOnFirstAuth == true, invoice.QuoteActivationDeadlineDays);
        }

        var users = action.LegacyUsers;
        var days = action.LegacyDays;
        var gigabytes = action.LegacyGigabytes;

        if (users == null || days == null || gigabytes == null)
        {
            throw new Exception(
                $"Invalid action: no quote on the invoice and no legacy limits [target={action.Target}, owner={action.Owner}, " +
                $"count={users}, days={days}, gigabytes={gigabytes}]");
        }

        return new PurchaseLimits(users, days, gigabytes.Value * StaticValues.BytesInGigLong, null, null);
    }
}
