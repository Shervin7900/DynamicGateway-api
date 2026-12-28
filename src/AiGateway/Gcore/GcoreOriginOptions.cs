namespace AiGateway.Gcore;

/// <summary>Origin pull settings used when configuring the Gcore CDN resource.</summary>
public sealed class GcoreOriginOptions
{
    public string Hostname { get; set; } = "dynamicgateway-api.ethiodeploy.app";
    public string Protocol { get; set; } = "HTTPS";
    public string HostHeader { get; set; } = "dynamicgateway-api.ethiodeploy.app";
    public bool VerifyTls { get; set; } = true;
}
