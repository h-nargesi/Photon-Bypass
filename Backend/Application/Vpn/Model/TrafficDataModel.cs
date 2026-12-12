namespace PhotonBypass.Application.Vpn.Model;

public class TrafficDataModel
{
    public string Title { get; set; } = null!;

    public TrafficRecordModel[] Collections { get; set; } = null!;

    public string[] Labels { get; set; } = null!;

    /// <summary>The full day title of each label column without the year (e.g. «07 آذر») — the chart tooltip.</summary>
    public string[] TooltipLabels { get; set; } = null!;
}

public class TrafficRecordModel
{
    public string Title { get; set; } = null!;

    public int[] Data { get; set; } = null!;
}