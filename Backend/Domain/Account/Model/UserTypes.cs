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

    AllowMonthly = 2,
    AllowSelfService = 4,
}