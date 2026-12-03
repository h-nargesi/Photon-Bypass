namespace PhotonBypass.Domain.Plan.Model;

/// <summary>
/// A plan as the purchase flow lists it: identity and caption only. The
/// calculator script is read for the one plan that is quoted
/// (<c>IPricingPlanRepository.GetForQuote</c>).
/// </summary>
public class PricingPlanChoice
{
    public int Id { get; set; }

    public int GroupId { get; set; }

    public string Name { get; set; } = null!;

    public string Title { get; set; } = null!;

    public string Description { get; set; } = null!;
}
