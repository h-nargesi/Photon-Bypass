using PhotonBypass.Domain.Account.Model;

namespace PhotonBypass.Portal.Requests;

public class SetRoleRequest
{
    public string? Target { get; set; }

    public AccountRole? Role { get; set; }
}
