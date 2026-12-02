using PhotonBypass.Domain.Account.Model;

namespace PhotonBypass.Portal.Requests;

public class SetAccountStatusRequest
{
    public int? AccountId { get; set; }

    public VpnAccountStatus? Status { get; set; }
}
