using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace AiGateway;

public sealed record ProviderInput(
    string Id, string Name, string BaseUrl, string Protocol, string ApiKey,
    bool Enabled = true, Dictionary<string, string>? ModelAliases = null);

public sealed record ProviderView(
    string Id, string Name, string BaseUrl, string Protocol, bool Enabled,
    IReadOnlyDictionary<string, string> ModelAliases);

internal sealed record StoredProvider(
    string Id, string Name, string BaseUrl, string Protocol, string ProtectedApiKey,
    bool Enabled, Dictionary<string, string> ModelAliases);

public sealed class ProviderStore
{
    private readonly string _path;
    private readonly IDataProtector _protector;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public ProviderStore(IDataProtectionProvider protection, IConfiguration config, IWebHostEnvironment env)
    {
        _protector = protection.CreateProtector("AiGateway.Provider.ApiKey.v1");
        _path = config["Gateway:ProviderStorePath"] ?? Path.Combine(env.ContentRootPath, "data", "providers.json");
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
    }

    public async Task<IReadOnlyList<ProviderView>> List()
    {
        await _gate.WaitAsync();
        try { return (await Read()).Select(ToView).ToArray(); }
        finally { _gate.Release(); }
    }

    internal async Task<(StoredProvider Provider, string ApiKey)?> FindForModel(string model, string protocol)
    {
        await _gate.WaitAsync();
        try
        {
            foreach (var p in await Read())
            {
                if (!p.Enabled || !string.Equals(p.Protocol, protocol, StringComparison.OrdinalIgnoreCase)) continue;
                if (p.ModelAliases.Count == 0 || p.ModelAliases.ContainsKey(model))
                    return (p, _protector.Unprotect(p.ProtectedApiKey));
            }
            return null;
        }
        finally { _gate.Release(); }
    }

    public async Task Upsert(ProviderInput input)
    {
        await _gate.WaitAsync();
        try
        {
            var all = (await Read()).ToList();
            var old = all.FindIndex(x => x.Id.Equals(input.Id, StringComparison.OrdinalIgnoreCase));
            var protectedKey = _protector.Protect(input.ApiKey);
            var item = new StoredProvider(input.Id.Trim(), input.Name.Trim(), input.BaseUrl.TrimEnd('/'),
                input.Protocol.ToLowerInvariant(), protectedKey, input.Enabled,
                input.ModelAliases ?? new Dictionary<string, string>());
            if (old >= 0) all[old] = item; else all.Add(item);
            await Write(all);
        }
        finally { _gate.Release(); }
    }

    public async Task Delete(string id)
    {
        await _gate.WaitAsync();
        try { await Write((await Read()).Where(x => !x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)).ToList()); }
        finally { _gate.Release(); }
    }

    private async Task<List<StoredProvider>> Read()
    {
        if (!File.Exists(_path)) return new();
        await using var stream = File.OpenRead(_path);
        return await JsonSerializer.DeserializeAsync<List<StoredProvider>>(stream, _json) ?? new();
    }

    private async Task Write(List<StoredProvider> providers)
    {
        var temp = _path + ".tmp";
        await using (var stream = File.Create(temp))
            await JsonSerializer.SerializeAsync(stream, providers, _json);
        File.Move(temp, _path, true);
    }

    private static ProviderView ToView(StoredProvider p) =>
        new(p.Id, p.Name, p.BaseUrl, p.Protocol, p.Enabled, p.ModelAliases);
}
