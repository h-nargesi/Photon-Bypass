namespace PhotonBypass.Application.Management.Model;

public class UserGroupRowModel
{
    public int Id { get; set; }

    public string Code { get; set; } = null!;

    public string Title { get; set; } = null!;

    public int? Threshold { get; set; }

    public bool IsSystem { get; set; }

    public DateTime Created { get; set; }

    public string CreatedTitle { get; set; } = null!;
}

public class SaveUserGroupModel
{
    public int? Id { get; set; }

    public string? Code { get; set; }

    public string? Title { get; set; }

    public int? Threshold { get; set; }
}

public class DeleteUserGroupModel
{
    public int? Id { get; set; }
}
