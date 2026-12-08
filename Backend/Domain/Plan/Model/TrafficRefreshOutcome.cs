namespace PhotonBypass.Domain.Plan.Model;

/// <summary>
/// The answer of an on-demand usage sync of one account (Docs/43). The value is
/// kind-agnostic: the layers above act on it without knowing the data plane.
/// </summary>
public enum TrafficRefreshOutcome
{
    /// <summary>
    /// The data plane has no on-demand sync (Docs/43 D3): the periodic one stays
    /// the only source and the caller proceeds. Zero on purpose — the benign
    /// value a caller gets when nothing declares the ability.
    /// </summary>
    Unsupported = 0,

    /// <summary>The usage was read from the data plane and written.</summary>
    Refreshed = 1,

    /// <summary>The last successful poll is younger than the minimum age; nothing was read.</summary>
    Fresh = 2,

    /// <summary>The realm's traffic sync was busy for the whole wait; nothing was read.</summary>
    Busy = 3,
}
