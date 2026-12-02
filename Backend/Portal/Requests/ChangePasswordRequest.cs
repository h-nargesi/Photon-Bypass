namespace PhotonBypass.Portal.Requests;

public class ChangePasswordRequest
{
    public string? Token { get; set; }

    public string? Password { get; set; }
}
