using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace AiGateway;

public sealed class GatewayProxy(IHttpClientFactory clients, ProviderStore providers, ILogger<GatewayProxy> logger)
{
    private readonly ConcurrentQueue<object> _usage = new();

    public object[] RecentUsage() => _usage.ToArray().Reverse().Take(100).ToArray();

    public async Task Forward(HttpContext context, string protocol)
    {
        var watch = Stopwatch.StartNew();
        string model = "";
        try
        {
            byte[] body = Array.Empty<byte>();
            if (context.Request.ContentLength is > 0 || context.Request.Headers.ContainsKey("Transfer-Encoding"))
            {
                using var ms = new MemoryStream();
                await context.Request.Body.CopyToAsync(ms, context.RequestAborted);
                body = ms.ToArray();
            }

            JsonObject? json = null;
            if (body.Length > 0)
            {
                try { json = JsonNode.Parse(body) as JsonObject; } catch { }
            }
            model = json?["model"]?.GetValue<string>() ?? "";
            // Gemini carries its model in the URL path, not in the JSON request body.
            if (protocol == "gemini")
            {
                const string geminiPrefix = "/v1beta/models/";
                var requestPath = context.Request.Path.Value ?? "";
                if (requestPath.StartsWith(geminiPrefix, StringComparison.Ordinal))
                {
                    var routeModel = requestPath[geminiPrefix.Length..]
                        .Split(new[] { ':', '/' }, StringSplitOptions.RemoveEmptyEntries)
                        .FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(routeModel))
                        model = routeModel;
                }
            }
            var match = await providers.FindForModel(model, protocol);
            if (match is null)
            {
                context.Response.StatusCode = (int)HttpStatusCode.BadGateway;
                await context.Response.WriteAsJsonAsync(new { error = new { message = $"No enabled {protocol} provider is configured for model '{model}'. Configure one in /admin." } });
                return;
            }

            var (provider, apiKey) = match.Value;
            if (json is not null && provider.ModelAliases.TryGetValue(model, out var upstreamModel))
            {
                json["model"] = upstreamModel;
                body = Encoding.UTF8.GetBytes(json.ToJsonString());
            }

            var path = context.Request.Path.Value ?? "/";
            if (protocol == "gemini" && provider.ModelAliases.TryGetValue(model, out var geminiModel))
                path = path.Replace("/models/" + model + ":", "/models/" + geminiModel + ":", StringComparison.Ordinal);
            var query = context.Request.QueryString.Value ?? "";
            var baseUri = provider.BaseUrl.TrimEnd('/');
            var target = baseUri + path + query;
            if (protocol == "gemini")
            {
                var separator = target.Contains('?') ? "&" : "?";
                target += separator + "key=" + Uri.EscapeDataString(apiKey);
            }

            using var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), target);
            if (body.Length > 0)
                request.Content = new ByteArrayContent(body);
            foreach (var header in context.Request.Headers)
            {
                if (header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase) ||
                    header.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase) ||
                    header.Key.Equals("X-Api-Key", StringComparison.OrdinalIgnoreCase) ||
                    header.Key.Equals("x-goog-api-key", StringComparison.OrdinalIgnoreCase) ||
                    header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) ||
                    header.Key.StartsWith("Cf-", StringComparison.OrdinalIgnoreCase)) continue;
                if (!request.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray()))
                    request.Content?.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
            }

            if (protocol == "openai") request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
            if (protocol == "anthropic")
            {
                request.Headers.TryAddWithoutValidation("x-api-key", apiKey);
                if (!request.Headers.Contains("anthropic-version"))
                    request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
            }

            using var response = await clients.CreateClient("upstream").SendAsync(request,
                HttpCompletionOption.ResponseHeadersRead, context.RequestAborted);
            context.Response.StatusCode = (int)response.StatusCode;
            foreach (var header in response.Headers)
                context.Response.Headers[header.Key] = header.Value.ToArray();
            foreach (var header in response.Content.Headers)
                context.Response.Headers[header.Key] = header.Value.ToArray();
            context.Response.Headers.Remove("transfer-encoding");
            await using var responseStream = await response.Content.ReadAsStreamAsync(context.RequestAborted);
            await responseStream.CopyToAsync(context.Response.Body, context.RequestAborted);
            watch.Stop();
            Track(protocol, provider.Id, model, (int)response.StatusCode, watch.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
        catch (Exception ex)
        {
            watch.Stop();
            Track(protocol, "unresolved", model, 502, watch.ElapsedMilliseconds);
            logger.LogError(ex, "Upstream gateway request failed for protocol {Protocol} and model {Model}", protocol, model);
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = 502;
                await context.Response.WriteAsJsonAsync(new { error = new { message = "Upstream gateway request failed. Check the gateway logs for details." } });
            }
        }
    }

    private void Track(string protocol, string provider, string model, int status, long elapsed)
    {
        _usage.Enqueue(new { timestamp = DateTimeOffset.UtcNow, protocol, provider, model, status, elapsedMs = elapsed });
        while (_usage.Count > 1000) _usage.TryDequeue(out _);
    }
}
