namespace PhotonBypass.Domain.Account.Model;

/// <summary>
/// One user ruled by a numeric group threshold (Docs/28 D4): the hourly wallet
/// sweep may touch them, and does when <see cref="Below"/> is set.
/// </summary>
public class GroupSweepRow
{
    public int UserId { get; set; }

    public bool Below { get; set; }
}
