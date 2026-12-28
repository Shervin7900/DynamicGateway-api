namespace AiGateway.Gcore;

/// <summary>Safe caching defaults for a dynamic AI API.</summary>
public sealed class GcoreCacheOptions
{
    /// <summary>Must remain false for authenticated and generated AI responses.</summary>
    public bool CacheApiResponses { get; set; } = false;

    /// <summary>Static assets may be cached only when explicitly enabled in Gcore.</summary>
    public bool CacheStaticAssets { get; set; } = false;

    public int StaticAssetTtlSeconds { get; set; } = 86400;

    public string[] BypassPaths { get; set; } =
    [
        "/v1/*",
        "/v1beta/*",
        "/admin/*",
        "/health",
        "/metrics"
    ];
}
