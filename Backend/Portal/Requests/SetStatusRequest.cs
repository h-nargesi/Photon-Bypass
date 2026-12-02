using PhotonBypass.Domain.Account.Model;

namespace PhotonBypass.Portal.Requests;

public class SetStatusRequest
{
    public string? Target { get; set; }

    public PanelUserStatus? Status { get; set; }
}
