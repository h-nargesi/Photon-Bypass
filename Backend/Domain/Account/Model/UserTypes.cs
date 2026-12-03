namespace PhotonBypass.Domain.Account.Model;

[Flags]
public enum UserTypes : byte
{
    None = 0,

    /// <summary>
    /// Retired (Docs/28). Bit 1 stays reserved so stored rows keep their value
    /// and the bit is not reused. Nothing reads it: a purchase always requires
    /// the balance to cover the price.
    /// </summary>
    OldUser = 1,

    /// <summary>
    /// Retired (Docs/29): the plan's calculator decides the day count. Bit 2
    /// stays reserved like <see cref="OldUser"/> and nothing reads it.
    /// </summary>
    AllowMonthly = 2,

    AllowSelfService = 4,
}