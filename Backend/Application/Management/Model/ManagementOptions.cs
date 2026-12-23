using System.ComponentModel.DataAnnotations;

namespace PhotonBypass.Application.Management.Model;

public class ManagementOptions
{
    public string? DefaultCertPath { get; set; }

    public string? DefaultPrivateKeyOVpn { get; set; }

    public List<PaymentCard>? PaymentCards { get; set; }

    public int ReceiptMaxBytes { get; set; } = 2_097_152;

    [Range(1, 10000)]
    public double UnmeteredPlanDemandGigabytes { get; set; } = 25;

    /// <summary>
    /// Minimum spacing between two x-ui UUID rotations per account (Docs/16 D4):
    /// each updateClient can restart Xray on the fallback path. Default 60
    /// minutes; 0 disables the throttle.
    /// </summary>
    [Range(0, 525_600)]
    public int MinUuidRotationMinutes { get; set; } = 60;

    /// <summary>
    /// Public self-service registration toggle (Docs/20 D11): off for the first
    /// release. Enabling it later creates independent (self-service) accounts.
    /// </summary>
    public bool AllowRegistration { get; set; }

    /// <summary>
    /// New-account sales freeze (Docs/42): when off — the first-release
    /// posture, like <see cref="AllowRegistration"/> — issuing a new VPN
    /// account (first or additional, self or on behalf) is refused for every
    /// non-admin actor; the admin keeps the on-behalf tool. Renewals,
    /// top-ups and the settlement of already-issued invoices are never
    /// gated. Changed through configuration + restart, and mirrored to the
    /// public app-config for the frontend form state.
    /// </summary>
    public bool AllowNewAccount { get; set; }

    /// <summary>
    /// Inactivity window after which renewing a VPN account requires the user
    /// to re-pick its realm (Docs/22 D6). Keeps the old hardcoded 7-day value
    /// of <c>PlanApplication</c>; conceptually coupled to — but independent
    /// from — <see cref="PhotonBypass.Domain.Account.Business.AccountBusiness.MaxDaysDeactivatePlanToDisable"/>.
    /// </summary>
    [Range(1, 365)]
    public int RealmReassignInactivityDays { get; set; } = 7;

    /// <summary>
    /// Queue cap (Docs/50 D9): the maximum number of grants queued behind an
    /// account's current grant. A purchase that would exceed the cap is refused
    /// with a friendly message — cancel-and-rebuy (D5) or renewal stays the way
    /// to change the queue.
    /// </summary>
    [Range(0, 10)]
    public int MaxQueuedGrants { get; set; } = 3;
}
