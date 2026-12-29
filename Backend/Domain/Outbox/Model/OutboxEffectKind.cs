namespace PhotonBypass.Domain.Outbox.Model;

/// <summary>
/// The effect kind of an outbox work item (Docs/52 §9, Docs/56 D6): with the
/// durable source and destination ids it forms the unique work key. A kind
/// decides what the source and destination reference — no other layer names
/// their meaning.
/// </summary>
public enum OutboxEffectKind : byte
{
    /// <summary>
    /// The server application of one grant: source = <c>Renewal.Id</c>,
    /// destination = <c>VpnAccount.Id</c>. Wired to its handler by the
    /// Phase 3 settlement (Docs/56 D10: no handler is registered yet).
    /// </summary>
    GrantApplication = 0,
}
