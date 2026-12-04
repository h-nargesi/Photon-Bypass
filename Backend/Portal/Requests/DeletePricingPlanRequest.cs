namespace PhotonBypass.Portal.Requests;

/// <summary>Deletes a pricing plan (Docs/32); the website plan and invoiced plans are never deletable.</summary>
public class DeletePricingPlanRequest
{
    public int? Id { get; set; }
}
