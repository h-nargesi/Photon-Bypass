namespace PhotonBypass.Domain.Plan.Entity;

/// <summary>
/// The stored place of a <c>Renewal</c> row in the sequential queue (Docs/50 D1/D11).
/// NULL (the column default, the legacy cohort) means "written before the sequential
/// settlement": the last NULL row of an account is its head with the stacked merged
/// limits and the earlier ones are consumed. A set state marks sequential rows — the
/// runtime states beyond the stored ones (pending activation, ended-by-traffic) are
/// derived by the timeline engine, never stored.
/// </summary>
public enum RenewalState : byte
{
    /// <summary>Appended behind an unconsumed grant: starts when the previous grant ends.</summary>
    Queued = 1,

    /// <summary>The head at write time — nothing usable was in front of it.</summary>
    Active = 2,

    /// <summary>The grant's timeline ended (backfilled by the D11 migration and later transitions).</summary>
    Consumed = 3,

    /// <summary>A first-auth grant whose activation deadline passed unused (D8).</summary>
    Expired = 4,

    /// <summary>Cancelled (D5, phase 8 — not written yet).</summary>
    Revoked = 5,
}
