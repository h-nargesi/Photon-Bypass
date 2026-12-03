namespace PhotonBypass.Portal.Requests;

/// <summary>Deletes a pricing group (Docs/28); the website group is never deletable.</summary>
public class DeleteUserGroupRequest
{
    public int? Id { get; set; }
}
