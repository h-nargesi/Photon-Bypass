namespace PhotonBypass.Portal.Requests;

public class RefreshPlanStateRequest
{
    /// <summary>VPN account whose usage is synced on demand (Docs/22 target contract).</summary>
    public int? AccountId { get; set; }
}
