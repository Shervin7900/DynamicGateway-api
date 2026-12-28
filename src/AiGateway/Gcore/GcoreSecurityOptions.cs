namespace AiGateway.Gcore;

/// <summary>Transport and origin security expectations for Gcore CDN.</summary>
public sealed class GcoreSecurityOptions
{
    public bool RedirectHttpToHttps { get; set; } = true;
    public bool RequireHttpsOrigin { get; set; } = true;
    public bool VerifyOriginTls { get; set; } = true;
}
