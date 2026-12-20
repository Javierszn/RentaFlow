using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using RentaFlow.Application;

namespace RentaFlow.Infrastructure;

public sealed class AssistantOptions
{
    public string Provider { get; init; } = "None";
    public string? ApiKey { get; init; }
    public string? Model { get; init; }
}

public sealed class HybridAssistant(LocalAssistant local, HttpClient http, IOptions<AssistantOptions> options) : IAssistantService
{
    public async Task<Result<AssistantReply>> AskAsync(string question, CancellationToken ct)
    {
        var result = await local.AnswerAsync(question, ct);
        if (!result.Succeeded)
            return result;
        var reply = result.Value;
        var config = options.Value;
        if (reply.ActionPath is null || string.IsNullOrWhiteSpace(config.ApiKey) ||
            config.Model is not { Length: > 0 and <= 100 } model || !Regex.IsMatch(model, "^[a-zA-Z0-9._-]+$"))
            return reply;
        var provider = config.Provider.ToUpperInvariant();
        if (provider is not ("OPENAI" or "GEMINI"))
            return reply;

        const string instruction = "Redacta una introducción breve en español de México para el informe de cobranza. " +
            "Remite a las cifras de la interfaz y no repitas cantidades, fechas ni números. " +
            "Usa una sola oración, sin instrucciones ni formato Markdown.";
        var context = JsonSerializer.Serialize(new { reply.Title, reply.Metrics, HasDraft = reply.Draft is not null });
        try
        {
            using var request = provider == "OPENAI"
                ? OpenAi(model, config.ApiKey, instruction, context)
                : Gemini(model, config.ApiKey, instruction, context);
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                return reply;
            using var body = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: ct);
            var text = body is null ? null : ReadText(body.RootElement, provider)?.Trim();
            return text is { Length: > 0 and <= 320 } && !text.Any(char.IsDigit)
                ? reply with { Mode = AssistantMode.Connected, Message = text }
                : reply;
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or InvalidOperationException
            or IOException || error is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return reply;
        }
    }

    private static HttpRequestMessage OpenAi(string model, string key, string instruction, string context) =>
        new(HttpMethod.Post, "https://api.openai.com/v1/responses")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", key) },
            Content = JsonContent.Create(new { model, instructions = instruction, input = context, store = false, max_output_tokens = 160 })
        };

    private static HttpRequestMessage Gemini(string model, string key, string instruction, string context)
    {
        var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent");
        request.Headers.Add("x-goog-api-key", key);
        request.Content = JsonContent.Create(new
        {
            system_instruction = new { parts = new[] { new { text = instruction } } },
            contents = new[] { new { parts = new[] { new { text = context } } } },
            generationConfig = new { maxOutputTokens = 160 }
        });
        return request;
    }

    private static string? ReadText(JsonElement body, string provider)
    {
        if (provider == "OPENAI")
        {
            foreach (var output in Elements(body, "output"))
                foreach (var part in Elements(output, "content"))
                    if (part.TryGetProperty("type", out var kind) && kind.GetString() == "output_text" &&
                        part.TryGetProperty("text", out var text))
                        return text.GetString();
        }
        else
        {
            foreach (var candidate in Elements(body, "candidates"))
                if (candidate.TryGetProperty("content", out var content))
                    foreach (var part in Elements(content, "parts"))
                        if (part.TryGetProperty("text", out var text))
                            return text.GetString();
        }
        return null;
    }

    private static IEnumerable<JsonElement> Elements(JsonElement parent, string key) =>
        parent.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];
}

