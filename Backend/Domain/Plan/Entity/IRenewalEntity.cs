namespace PhotonBypass.Domain.Plan.Entity;

public interface IRenewalEntity
{
    public byte? SimultaneousUser { get; }

    public long? TrafficLimit { get; }

    public short? TimeLimitInDays { get; }

    /// <summary>First-auth lifecycle flag (Docs/39): drives the plan-title suffix.</summary>
    public bool FirstAuth { get; }
}