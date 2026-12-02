namespace PhotonBypass.Application.Management.Model;

/// <summary>
/// Body of <c>set-ssh-key</c> (Docs/20 D5): the private key of an existing
/// row, read in the browser from the uploaded file. Null or blank removes
/// the stored key — refused while the row is in the tunnel transport.
/// </summary>
public class SetServerSshKeyModel
{
    public int Id { get; set; }

    public string? PrivateKey { get; set; }
}
