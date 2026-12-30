using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Hosting;

namespace AiGateway;

public sealed record TelegramChatPreference(string Language = "en", string? Model = null);

public sealed class TelegramChatStore
{
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public TelegramChatStore(IConfiguration configuration, IWebHostEnvironment environment)
    {
        var providerPath = configuration["Gateway:ProviderStorePath"]
            ?? Path.Combine(environment.ContentRootPath, "data", "providers.json");
        _path = configuration["Telegram:StatePath"]
            ?? Path.Combine(Path.GetDirectoryName(providerPath) ?? environment.ContentRootPath, "telegram-chats.json");
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
    }

    public async Task<TelegramChatPreference> GetAsync(string chatId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var all = await ReadAsync(ct);
            return all.TryGetValue(chatId, out var value) ? value : new TelegramChatPreference();
        }
        finally { _gate.Release(); }
    }

    public async Task SetLanguageAsync(string chatId, string language, CancellationToken ct = default)
    {
        await UpdateAsync(chatId, current => current with { Language = language == "fa" ? "fa" : "en" }, ct);
    }

    public async Task SetModelAsync(string chatId, string model, CancellationToken ct = default)
    {
        await UpdateAsync(chatId, current => current with { Model = model }, ct);
    }

    private async Task UpdateAsync(string chatId, Func<TelegramChatPreference, TelegramChatPreference> update, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var all = await ReadAsync(ct);
            var current = all.TryGetValue(chatId, out var value) ? value : new TelegramChatPreference();
            all[chatId] = update(current);
            var temp = _path + ".tmp";
            await using (var stream = File.Create(temp))
                await JsonSerializer.SerializeAsync(stream, all, _json, ct);
            File.Move(temp, _path, true);
        }
        finally { _gate.Release(); }
    }

    private async Task<Dictionary<string, TelegramChatPreference>> ReadAsync(CancellationToken ct)
    {
        if (!File.Exists(_path)) return new(StringComparer.Ordinal);
        await using var stream = File.OpenRead(_path);
        return await JsonSerializer.DeserializeAsync<Dictionary<string, TelegramChatPreference>>(stream, _json, ct)
            ?? new(StringComparer.Ordinal);
    }
}

public sealed class TelegramAiService(
    IHttpClientFactory clients,
    ProviderStore providers,
    IConfiguration configuration,
    ILogger<TelegramAiService> logger)
{
    private sealed record ChatMessage(string Role, string Content);
    private readonly ConcurrentDictionary<string, List<ChatMessage>> _history = new();

    public string DefaultModel => configuration["Telegram:DefaultModel"]
        ?? configuration["TELEGRAM_DEFAULT_MODEL"] ?? "";

    public async Task<bool> IsModelAvailableAsync(string model, CancellationToken ct)
    {
        foreach (var protocol in new[] { "openai", "anthropic", "gemini" })
            if (await providers.FindForModel(model, protocol) is not null) return true;
        return false;
    }

    public async Task<string> ReplyAsync(string conversationId, string model, string prompt, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(model))
            throw new InvalidOperationException("No model is selected. Configure TELEGRAM_DEFAULT_MODEL or choose one with /models and /model.");
        var match = await FindProviderAsync(model);
        if (match is null)
            throw new InvalidOperationException($"No enabled provider is configured for model '{model}'. Check /models and the gateway admin dashboard.");

        var (provider, apiKey) = match.Value;
        var history = _history.GetOrAdd(conversationId, _ => new List<ChatMessage>());
        List<ChatMessage> messages;
        lock (history) messages = history.TakeLast(12).ToList();
        messages.Add(new ChatMessage("user", prompt));

        var responseText = provider.Protocol.ToLowerInvariant() switch
        {
            "openai" => await OpenAiAsync(provider, apiKey, model, messages, ct),
            "anthropic" => await AnthropicAsync(provider, apiKey, model, messages, ct),
            "gemini" => await GeminiAsync(provider, apiKey, model, messages, ct),
            _ => throw new InvalidOperationException($"Unsupported provider protocol '{provider.Protocol}'.")
        };

        lock (history)
        {
            history.Add(new ChatMessage("user", prompt));
            history.Add(new ChatMessage("assistant", responseText));
            while (history.Count > 20) history.RemoveAt(0);
        }
        return responseText;
    }

    public void ClearHistory(string conversationId) => _history.TryRemove(conversationId, out _);

    public async Task<IReadOnlyList<(string Protocol, string Name, string[] Models)>> ListModelsAsync()
    {
        var list = await providers.List();
        return list.Where(p => p.Enabled).Select(p =>
            (p.Protocol, p.Name, p.ModelAliases.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray()))
            .ToArray();
    }

    private async Task<(StoredProvider Provider, string ApiKey)?> FindProviderAsync(string model)
    {
        foreach (var protocol in new[] { "openai", "anthropic", "gemini" })
        {
            var found = await providers.FindForModel(model, protocol);
            if (found is not null) return found;
        }
        return null;
    }

    private async Task<string> OpenAiAsync(StoredProvider provider, string apiKey, string model, List<ChatMessage> messages, CancellationToken ct)
    {
        var upstreamModel = provider.ModelAliases.TryGetValue(model, out var alias) ? alias : model;
        var payload = new { model = upstreamModel, messages = messages.Select(m => new { role = m.Role, content = m.Content }), temperature = 0.7 };
        using var request = new HttpRequestMessage(HttpMethod.Post, provider.BaseUrl.TrimEnd('/') + "/v1/chat/completions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Content = JsonContent.Create(payload);
        return await SendAndExtractAsync(request, "openai", ct);
    }

    private async Task<string> AnthropicAsync(StoredProvider provider, string apiKey, string model, List<ChatMessage> messages, CancellationToken ct)
    {
        var upstreamModel = provider.ModelAliases.TryGetValue(model, out var alias) ? alias : model;
        var payload = new { model = upstreamModel, max_tokens = 2048, messages = messages.Select(m => new { role = m.Role, content = m.Content }) };
        using var request = new HttpRequestMessage(HttpMethod.Post, provider.BaseUrl.TrimEnd('/') + "/v1/messages");
        request.Headers.TryAddWithoutValidation("x-api-key", apiKey);
        request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        request.Content = JsonContent.Create(payload);
        return await SendAndExtractAsync(request, "anthropic", ct);
    }

    private async Task<string> GeminiAsync(StoredProvider provider, string apiKey, string model, List<ChatMessage> messages, CancellationToken ct)
    {
        var upstreamModel = provider.ModelAliases.TryGetValue(model, out var alias) ? alias : model;
        var contents = messages.Select(m => new
        {
            role = m.Role == "assistant" ? "model" : "user",
            parts = new[] { new { text = m.Content } }
        });
        var url = provider.BaseUrl.TrimEnd('/') + "/v1beta/models/" + Uri.EscapeDataString(upstreamModel) +
            ":generateContent?key=" + Uri.EscapeDataString(apiKey);
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Content = JsonContent.Create(new { contents, generationConfig = new { temperature = 0.7, maxOutputTokens = 2048 } });
        return await SendAndExtractAsync(request, "gemini", ct);
    }

    private async Task<string> SendAndExtractAsync(HttpRequestMessage request, string protocol, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        using var response = await clients.CreateClient("upstream").SendAsync(request, timeout.Token);
        var body = await response.Content.ReadAsStringAsync(timeout.Token);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Telegram AI request failed with protocol {Protocol} and HTTP {StatusCode}.", protocol, (int)response.StatusCode);
            throw new InvalidOperationException($"The AI provider returned HTTP {(int)response.StatusCode}. Check the provider configuration in /admin.");
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        if (protocol == "openai" &&
            root.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0 &&
            choices[0].TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content))
        {
            if (content.ValueKind == JsonValueKind.String) return content.GetString() ?? "";
            if (content.ValueKind == JsonValueKind.Array)
                return string.Join("\n", content.EnumerateArray().Where(x => x.TryGetProperty("text", out _)).Select(x => x.GetProperty("text").GetString()));
        }
        if (protocol == "anthropic" && root.TryGetProperty("content", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
            return string.Join("\n", blocks.EnumerateArray().Where(x => x.TryGetProperty("text", out _)).Select(x => x.GetProperty("text").GetString()));
        if (protocol == "gemini" && root.TryGetProperty("candidates", out var candidates) && candidates.GetArrayLength() > 0 &&
            candidates[0].TryGetProperty("content", out var candidateContent) &&
            candidateContent.TryGetProperty("parts", out var parts))
            return string.Join("\n", parts.EnumerateArray().Where(x => x.TryGetProperty("text", out _)).Select(x => x.GetProperty("text").GetString()));

        throw new InvalidOperationException("The provider response did not contain a text reply.");
    }
}

public sealed class TelegramBotService(
    IHttpClientFactory clients,
    IConfiguration configuration,
    TelegramChatStore chats,
    TelegramAiService ai,
    ILogger<TelegramBotService> logger) : BackgroundService
{
    private long _nextUpdateOffset;
    private string Token => configuration["Telegram:BotToken"] ?? configuration["TELEGRAM_BOT_TOKEN"] ?? "";

    public async Task<(bool Connected, string Status, string? Username)> CheckConnectivityAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Token)) return (false, "not_configured", null);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(6));
            using var response = await clients.CreateClient("telegram").GetAsync($"https://api.telegram.org/bot{Token}/getMe", timeout.Token);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            var root = document.RootElement;
            if (!response.IsSuccessStatusCode || !root.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True)
                return (false, "telegram_unavailable_or_invalid_token", null);
            var username = root.GetProperty("result").TryGetProperty("username", out var name) ? name.GetString() : null;
            return (true, "connected", username);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (false, "timeout", null); }
        catch (HttpRequestException) { return (false, "network_error", null); }
        catch (JsonException) { return (false, "invalid_response", null); }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (string.IsNullOrWhiteSpace(Token))
            {
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
                continue;
            }
            try
            {
                var url = $"https://api.telegram.org/bot{Token}/getUpdates?offset={_nextUpdateOffset}&timeout=25&allowed_updates=%5B%22message%22%5D";
                using var response = await clients.CreateClient("telegram").GetAsync(url, stoppingToken);
                var body = await response.Content.ReadAsStringAsync(stoppingToken);
                if (!response.IsSuccessStatusCode)
                {
                    logger.LogWarning("Telegram polling returned HTTP {StatusCode}.", (int)response.StatusCode);
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                    continue;
                }
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement;
                if (!root.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True ||
                    !root.TryGetProperty("result", out var updates) || updates.ValueKind != JsonValueKind.Array)
                {
                    logger.LogWarning("Telegram polling returned an invalid update payload.");
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                    continue;
                }
                foreach (var update in updates.EnumerateArray())
                {
                    if (update.TryGetProperty("update_id", out var updateId) && updateId.TryGetInt64(out var id))
                        _nextUpdateOffset = Math.Max(_nextUpdateOffset, id + 1);
                    try { await ProcessUpdateAsync(update, stoppingToken); }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogWarning(ex, "Telegram update processing failed.");
                        if (update.TryGetProperty("message", out var msg) && msg.TryGetProperty("chat", out var chat) &&
                            chat.TryGetProperty("id", out var chatId))
                            await SendTextAsync(chatId.ToString(), "Sorry, I couldn't process that request. Please try again.", stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is HttpRequestException or JsonException)
            {
                logger.LogWarning(ex, "Telegram polling failed; retrying shortly.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task ProcessUpdateAsync(JsonElement update, CancellationToken ct)
    {
        if (!update.TryGetProperty("message", out var message) ||
            !message.TryGetProperty("chat", out var chat) || !chat.TryGetProperty("id", out var chatIdElement)) return;
        var chatId = chatIdElement.ToString();
        var isPrivate = chat.TryGetProperty("type", out var type) && type.GetString() == "private";
        if (!message.TryGetProperty("text", out var textElement)) return;
        var text = textElement.GetString()?.Trim();
        if (string.IsNullOrWhiteSpace(text)) return;
        var command = text.Split(' ', 2)[0].Split('@', 2)[0].ToLowerInvariant();
        var args = text.Contains(' ') ? text[(text.IndexOf(' ') + 1)..].Trim() : "";
        var preference = await chats.GetAsync(chatId, ct);

        if (command == "/chatid")
        {
            await SendTextAsync(chatId, $"Chat ID: {chatId}\nAdd this value to TELEGRAM_CHAT_ID (private chat) or TELEGRAM_PUBLIC_CHAT_ID (group) in your hosting environment.", ct);
            return;
        }
        if (!IsAllowed(chatId))
        {
            await SendTextAsync(chatId, "This chat is not enabled yet. Send /chatid, then add the returned ID to TELEGRAM_CHAT_ID or TELEGRAM_PUBLIC_CHAT_ID and restart the app.", ct);
            return;
        }

        var action = text.StartsWith('/') ? command : text.ToLowerInvariant();
        switch (action)
        {
            case "/start":
            case "/menu":
                await ShowMenuAsync(chatId, isPrivate, preference.Language, ct);
                await SendTextAsync(chatId, preference.Language == "fa" ? "سلام! پیام خود را بفرستید تا از طریق DynamicGateway پاسخ بدهم." : "Welcome! Send me a message and I'll answer through your DynamicGateway providers.", ct);
                break;
            case "/help":
            case "❔ help":
            case "❔ راهنما":
                await SendTextAsync(chatId, HelpText(preference.Language), ct);
                break;
            case "/status":
            case "📊 status":
            case "📊 وضعیت":
                var selectedModel = preference.Model ?? ai.DefaultModel;
                await SendTextAsync(chatId, preference.Language == "fa"
                    ? $"وضعیت ربات: فعال\nمدل: {selectedModel}\nزبان: فارسی"
                    : $"Bot: running\nSelected model: {(string.IsNullOrWhiteSpace(selectedModel) ? "not configured" : selectedModel)}\nLanguage: English", ct);
                break;
            case "/language":
            case "🌐 language":
            case "🌐 زبان":
            case "🌐 تغییر زبان":
                await SendLanguageMenuAsync(chatId, preference.Language, ct);
                break;
            case "english 🇬🇧":
            case "🇬🇧 english":
                await chats.SetLanguageAsync(chatId, "en", ct);
                await SendTextAsync(chatId, "Language set to English.", ct);
                await ShowMenuAsync(chatId, isPrivate, "en", ct);
                break;
            case "فارسی 🇮🇷":
            case "🇮🇷 فارسی":
                await chats.SetLanguageAsync(chatId, "fa", ct);
                await SendTextAsync(chatId, "زبان به فارسی تغییر کرد.", ct);
                await ShowMenuAsync(chatId, isPrivate, "fa", ct);
                break;
            case "/models":
            case "🤖 models":
            case "🤖 مدل‌ها":
                await SendModelsAsync(chatId, preference.Language, ct);
                break;
            case "/model":
                if (string.IsNullOrWhiteSpace(args))
                {
                    await SendTextAsync(chatId, "Usage: /model MODEL_ALIAS", ct);
                    break;
                }
                if (!await ai.IsModelAvailableAsync(args, ct))
                {
                    await SendTextAsync(chatId, $"Model '{args}' is not enabled. Use /models to see configured aliases.", ct);
                    break;
                }
                await chats.SetModelAsync(chatId, args, ct);
                await SendTextAsync(chatId, $"Model set to {args}.", ct);
                break;
            case "/clear":
            case "🧹 clear chat":
            case "🧹 پاک کردن گفتگو":
                var sender = message.TryGetProperty("from", out var from) && from.TryGetProperty("id", out var fromId) ? fromId.ToString() : chatId;
                ai.ClearHistory(isPrivate ? chatId : chatId + ":" + sender);
                await SendTextAsync(chatId, "Conversation history cleared.", ct);
                break;
            case "/website":
            case "/site":
                var website = configuration["WEBSITE_URL"] ?? configuration["Telegram:WebsiteUrl"];
                if (Uri.TryCreate(website, UriKind.Absolute, out var websiteUri) && websiteUri.Scheme == "https")
                    await SendUrlButtonAsync(chatId, "Open DynamicGateway", websiteUri.ToString(), ct);
                else await SendTextAsync(chatId, "Website link is not configured. Set WEBSITE_URL to your public HTTPS app URL.", ct);
                break;
            case "/subscribe":
            case "/unsubscribe":
                await SendTextAsync(chatId, "This AI bot has no scheduled notifications to subscribe to. Use /help to see available commands.", ct);
                break;
            default:
                if (text.StartsWith('/'))
                {
                    await SendTextAsync(chatId, "Unknown command. Send /help to see available commands.", ct);
                    break;
                }
                var senderId = message.TryGetProperty("from", out var user) && user.TryGetProperty("id", out var userId) ? userId.ToString() : chatId;
                var conversationId = isPrivate ? chatId : chatId + ":" + senderId;
                var model = preference.Model ?? ai.DefaultModel;
                try
                {
                    await SendChatActionAsync(chatId, "typing", ct);
                    var answer = await ai.ReplyAsync(conversationId, model, text, ct);
                    await SendLongTextAsync(chatId, answer, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Telegram AI reply failed for configured chat {ChatId}.", chatId);
                    await SendTextAsync(chatId, ex.Message, ct);
                }
                break;
        }
    }

    private bool IsAllowed(string chatId)
    {
        var configured = new[] {
            configuration["Telegram:ChatId"], configuration["TELEGRAM_CHAT_ID"],
            configuration["Telegram:PublicChatId"], configuration["TELEGRAM_PUBLIC_CHAT_ID"]
        }.Where(x => !string.IsNullOrWhiteSpace(x)).SelectMany(x => x!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return configured.Contains(chatId, StringComparer.Ordinal);
    }

    private async Task SendModelsAsync(string chatId, string language, CancellationToken ct)
    {
        var models = await ai.ListModelsAsync();
        var lines = models.SelectMany(p => p.Models.Select(m => $"• {m} ({p.Name}, {p.Protocol})")).ToArray();
        var defaultModel = ai.DefaultModel;
        var intro = language == "fa" ? "مدل‌های فعال در درگاه:" : "Enabled model aliases in your gateway:";
        var text = lines.Length > 0 ? intro + "\n" + string.Join("\n", lines) :
            (string.IsNullOrWhiteSpace(defaultModel)
                ? "No model aliases are configured. Add model aliases to a provider in /admin, then use /models."
                : $"No aliases are listed. The configured default is: {defaultModel}");
        await SendTextAsync(chatId, text + "\nUse /model MODEL_ALIAS to select one.", ct);
    }

    private async Task ShowMenuAsync(string chatId, bool isPrivate, string language, CancellationToken ct)
    {
        var fa = language == "fa";
        var keyboard = new
        {
            keyboard = new[] {
                new[] { new { text = fa ? "🤖 مدل‌ها" : "🤖 Models" }, new { text = fa ? "🌐 تغییر زبان" : "🌐 Language" } },
                new[] { new { text = fa ? "📊 وضعیت" : "📊 Status" }, new { text = fa ? "🧹 پاک کردن گفتگو" : "🧹 Clear chat" } },
                new[] { new { text = fa ? "❔ راهنما" : "❔ Help" } }
            },
            resize_keyboard = true,
            is_persistent = true,
            input_field_placeholder = fa ? "پیام خود را بنویسید..." : "Message your AI gateway..."
        };
        await SendMessageAsync(chatId, fa ? "منوی DynamicGateway" : "DynamicGateway menu", keyboard, ct);
    }

    private async Task SendLanguageMenuAsync(string chatId, string language, CancellationToken ct)
    {
        var keyboard = new { keyboard = new[] {
            new[] { new { text = "English 🇬🇧" }, new { text = "فارسی 🇮🇷" } }
        }, resize_keyboard = true, one_time_keyboard = true };
        await SendMessageAsync(chatId, language == "fa" ? "زبان پیام‌ها را انتخاب کنید." : "Choose your message language.", keyboard, ct);
    }

    private async Task SendUrlButtonAsync(string chatId, string title, string url, CancellationToken ct)
    {
        var markup = new { inline_keyboard = new[] { new[] { new { text = title, url } } } };
        await SendMessageAsync(chatId, title, markup, ct);
    }

    private async Task SendChatActionAsync(string chatId, string action, CancellationToken ct)
    {
        var payload = new { chat_id = chatId, action };
        using var response = await clients.CreateClient("telegram").PostAsJsonAsync($"https://api.telegram.org/bot{Token}/sendChatAction", payload, ct);
        response.EnsureSuccessStatusCode();
    }

    private async Task SendLongTextAsync(string chatId, string text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) text = "(The model returned an empty response.)";
        for (var offset = 0; offset < text.Length; offset += 3900)
            await SendTextAsync(chatId, text.Substring(offset, Math.Min(3900, text.Length - offset)), ct);
    }

    private Task SendTextAsync(string chatId, string text, CancellationToken ct) =>
        SendMessageAsync(chatId, text, null, ct);

    private async Task SendMessageAsync(string chatId, string text, object? replyMarkup, CancellationToken ct)
    {
        var payload = new Dictionary<string, object?> { ["chat_id"] = chatId, ["text"] = text, ["disable_web_page_preview"] = true };
        if (replyMarkup is not null) payload["reply_markup"] = replyMarkup;
        using var response = await clients.CreateClient("telegram").PostAsJsonAsync($"https://api.telegram.org/bot{Token}/sendMessage", payload, ct);
        response.EnsureSuccessStatusCode();
    }

    private static string HelpText(string language) => language == "fa"
        ? "دستورات ربات:\n/start یا /menu — نمایش منو\n/models — فهرست مدل‌ها\n/model نام‌مدل — انتخاب مدل\n/clear — پاک کردن تاریخچه گفتگو\n/language — تغییر زبان\n/status — وضعیت ربات\n/chatid — شناسه چت برای تنظیم دسترسی\n/website — باز کردن وب‌سایت\n/help — راهنما\n\nبرای گفتگو، پیام خود را ارسال کنید."
        : "Bot commands:\n/start or /menu — open the menu\n/models — list enabled model aliases\n/model MODEL_ALIAS — select a model\n/clear — clear conversation context\n/language — choose English or Persian\n/status — bot status and selected model\n/chatid — show this chat ID for access setup\n/website — open the website\n/help — show this help\n\nSend any regular message to chat with your configured AI provider.";
}
