namespace AiGateway.Gcore;

/// <summary>
/// Describes the Gcore CDN resource that fronts this gateway.
/// Gcore provisions the edge resource in its control plane; this class binds
/// the matching non-secret application settings for diagnostics and operations.
/// </summary>
public sealed class GcoreCdnOptions
{
    public const string SectionName = "Gcore";

    public bool Enabled { get; set; }
    public string CdnHostname { get; set; } = "";
    public GcoreOriginOptions Origin { get; set; } = new();
    public GcoreCacheOptions Caching { get; set; } = new();
    public GcoreSecurityOptions Security { get; set; } = new();
}
