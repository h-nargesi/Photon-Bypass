using PhotonBypass.Domain.Account.Model;

namespace PhotonBypass.Portal.Requests;

public class SetTypeRequest
{
    public string? Target { get; set; }

    public PanelUserType? Type { get; set; }
}
