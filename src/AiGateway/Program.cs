using System.Text;
using System.Text.Json;
using AiGateway;
using Microsoft.AspNetCore.DataProtection;
using Prometheus;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDataProtection().SetApplicationName("AiGateway")
    .PersistKeysToFileSystem(new DirectoryInfo(builder.Configuration["Gateway:DataProtectionPath"] ?? "/app/keys"));
builder.Services.AddSingleton<ProviderStore>();
builder.Services.AddHttpClient("upstream").ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    PooledConnectionLifetime = TimeSpan.FromMinutes(10),
    AutomaticDecompression = System.Net.DecompressionMethods.All
});
builder.Services.AddSingleton<GatewayProxy>();

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/admin"))
    {
        if (context.Request.Path == "/admin" || context.Request.Path == "/admin/")
        {
            await next();
            return;
        }
        var expected = app.Configuration["Gateway:AdminApiKey"] ?? "";
        var supplied = context.Request.Headers["X-Admin-Key"].ToString();
        if (string.IsNullOrWhiteSpace(expected) || !CryptographicEquals(expected, supplied))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsync("Admin authentication required.");
            return;
        }
    }
    else if (context.Request.Path != "/" && !context.Request.Path.StartsWithSegments("/health") && !context.Request.Path.StartsWithSegments("/metrics"))
    {
        var supplied = context.Request.Headers["X-Api-Key"].ToString();
        if (string.IsNullOrEmpty(supplied)) supplied = context.Request.Headers["x-goog-api-key"].ToString();
        if (string.IsNullOrEmpty(supplied) && context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            supplied = context.Request.Headers.Authorization.ToString()[7..].Trim();

        var legacyKey = app.Configuration["Gateway:ClientApiKey"] ?? "";
        var keyConfig = app.Configuration["Gateway:ClientApiKeys"] ?? "";
        Dictionary<string, string[]> keyPolicies;
        try
        {
            keyPolicies = string.IsNullOrWhiteSpace(keyConfig)
                ? new(StringComparer.Ordinal)
                : JsonSerializer.Deserialize<Dictionary<string, string[]>>(keyConfig) ?? new(StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await context.Response.WriteAsync("Gateway:ClientApiKeys must be a JSON object mapping API keys to arrays of allowed agent/model aliases.");
            return;
        }

        string[]? allowedModels = null;
        var keyIsValid = !string.IsNullOrWhiteSpace(legacyKey) && CryptographicEquals(legacyKey, supplied);
        if (!keyIsValid)
        {
            foreach (var entry in keyPolicies)
            {
                if (CryptographicEquals(entry.Key, supplied))
                {
                    keyIsValid = true;
                    allowedModels = entry.Value;
                    break;
                }
            }
        }

        if (!keyIsValid)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsync("A valid gateway API key is required.");
            return;
        }

        if (allowedModels is not null && !allowedModels.Contains("*", StringComparer.Ordinal))
        {
            string? requestedModel = null;
            if (context.Request.Path.StartsWithSegments("/v1beta/models"))
            {
                var remainder = context.Request.Path.Value?["/v1beta/models/".Length..] ?? "";
                requestedModel = remainder.Split(new[] { ':', '/' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            }
            else if (context.Request.ContentLength != 0)
            {
                context.Request.EnableBuffering();
                try
                {
                    using var body = await JsonDocument.ParseAsync(context.Request.Body);
                    if (body.RootElement.TryGetProperty("model", out var modelElement) && modelElement.ValueKind == JsonValueKind.String)
                        requestedModel = modelElement.GetString();
                }
                catch (JsonException) { }
                finally { context.Request.Body.Position = 0; }
            }

            if (string.IsNullOrWhiteSpace(requestedModel) ||
                !allowedModels.Contains(requestedModel, StringComparer.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsync("This API key is not permitted to use the requested agent/model.");
                return;
            }
        }
    }
    await next();
});

app.UseHttpMetrics();
app.MapMetrics("/metrics");
app.MapGet("/", async context =>
{
    context.Response.ContentType = "text/html; charset=utf-8";
    await context.Response.SendFileAsync(Path.Combine(app.Environment.ContentRootPath, "wwwroot", "index.html"));
});
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "AiGateway" }));
app.MapGet("/admin", async context =>
{
    context.Response.ContentType = "text/html; charset=utf-8";
    await context.Response.SendFileAsync(Path.Combine(app.Environment.ContentRootPath, "wwwroot", "admin.html"));
});
app.MapGet("/admin/api/providers", (ProviderStore store) => Results.Ok(store.List()));
app.MapPost("/admin/api/providers", async (ProviderInput input, ProviderStore store) =>
{
    if (string.IsNullOrWhiteSpace(input.Id) || string.IsNullOrWhiteSpace(input.Name) ||
        string.IsNullOrWhiteSpace(input.BaseUrl) || !Uri.TryCreate(input.BaseUrl, UriKind.Absolute, out var uri) ||
        (uri.Scheme != Uri.UriSchemeHttps && !app.Environment.IsDevelopment()))
        return Results.BadRequest(new { error = "Provide id, name, and a valid HTTPS baseUrl (HTTP is allowed only in Development)." });
    if (input.Protocol is not ("openai" or "anthropic" or "gemini"))
        return Results.BadRequest(new { error = "protocol must be openai, anthropic, or gemini." });
    if (string.IsNullOrWhiteSpace(input.ApiKey))
        return Results.BadRequest(new { error = "apiKey is required when creating or updating a provider." });
    await store.Upsert(input);
    return Results.Ok(new { saved = true, id = input.Id });
});
app.MapDelete("/admin/api/providers/{id}", async (string id, ProviderStore store) =>
{
    await store.Delete(id);
    return Results.NoContent();
});
app.MapGet("/admin/api/usage", (GatewayProxy proxy) => Results.Ok(proxy.RecentUsage()));

var proxy = app.Services.GetRequiredService<GatewayProxy>();
app.MapPost("/v1/chat/completions", (HttpContext c) => proxy.Forward(c, "openai"));
app.MapPost("/v1/responses", (HttpContext c) => proxy.Forward(c, "openai"));
app.MapMethods("/v1/messages", new[] { "POST" }, (HttpContext c) => proxy.Forward(c, "anthropic"));
app.MapMethods("/v1beta/models/{**rest}", new[] { "GET", "POST" }, (HttpContext c) => proxy.Forward(c, "gemini"));
app.MapFallback((HttpContext c) => Results.NotFound(new { error = "No gateway route for this path." }));

app.Run();

static bool CryptographicEquals(string expected, string supplied)
{
    var a = Encoding.UTF8.GetBytes(expected);
    var b = Encoding.UTF8.GetBytes(supplied);
    return a.Length == b.Length && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(a, b);
}

public partial class Program { }
