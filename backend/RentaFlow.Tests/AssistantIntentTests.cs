using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RentaFlow.Application;
using RentaFlow.Infrastructure;
using Xunit;

namespace RentaFlow.Tests;

public sealed class AssistantIntentTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    [Theory]
    [InlineData("¿Qué contrato se acabo?", AssistantIntent.ClosedContracts)]
    [InlineData("¿Qué contrato se acabó?", AssistantIntent.ClosedContracts)]
    [InlineData("¿Cuáles contratos dieron por terminados?", AssistantIntent.ClosedContracts)]
    [InlineData("¿Qué arrendamientos caducaron?", AssistantIntent.ClosedContracts)]
    [InlineData("¿Cuál de los contratos venció?", AssistantIntent.ClosedContracts)]
    [InlineData("Contratos vencidos y expirados", AssistantIntent.ClosedContracts)]
    [InlineData("¿A quién se le acabó el contrato?", AssistantIntent.ClosedContracts)]
    [InlineData("¿Cuáles terminaron?", AssistantIntent.ClosedContracts)]
    [InlineData("caducados", AssistantIntent.ClosedContracts)]
    [InlineData("¿Ya expiraron?", AssistantIntent.ClosedContracts)]
    [InlineData("Contratos que caducan este mes", AssistantIntent.Expirations)]
    [InlineData("Contratos que caducarán en 60 días", AssistantIntent.Expirations)]
    [InlineData("¿Qué contratos están por terminar?", AssistantIntent.Expirations)]
    [InlineData("Cargos vencidos", AssistantIntent.Debts)]
    [InlineData("Facturas que expiraron", AssistantIntent.Unknown)]
    [InlineData("¿Me haces la radiografía de julio?", AssistantIntent.Unknown)]
    public void DistinguishesClosedContractsFromUpcomingContractsAndOverdueCharges(string question, AssistantIntent intent) =>
        LocalAssistant.Classify(question).Should().Be(intent);

    [Theory]
    [InlineData("OpenAI", "api.openai.com")]
    [InlineData("Gemini", "generativelanguage.googleapis.com")]
    public async Task UnknownPromptUsesProviderLabelThenLiveDataAndFallsBackOnInvalidLabelOrFailure(string provider, string host)
    {
        const string question = "¿Me haces la radiografía de 2026-07?";
        var handler = new ClassificationHandler(provider, host, question);
        await using var factory = new RentaFlowFactory(services =>
        {
            services.AddSingleton<IOptions<AssistantOptions>>(Options.Create(new AssistantOptions
            {
                Provider = provider, Model = "test-model", ApiKey = "test-key"
            }));
            services.AddHttpClient<IAssistantService, HybridAssistant>().ConfigurePrimaryHttpMessageHandler(() => handler);
        });
        await factory.PrepareAsync();
        var organization = await factory.ProvisionAsync();
        using var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest(organization, RentaFlowFactory.AdminEmail, RentaFlowFactory.Password), Json);
        login.EnsureSuccessStatusCode();
        var tokens = await login.Content.ReadFromJsonAsync<TokenResponse>(Json);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens!.AccessToken);

        var dashboard = await client.GetFromJsonAsync<DashboardView>("/api/dashboard/summary?month=2026-07", Json);
        var classified = await AskAsync();
        classified.Mode.Should().Be(AssistantMode.Connected);
        classified.Title.Should().Be("Resumen financiero · 2026-07");
        classified.Metrics.Should().ContainSingle(x => x.Label == "Cobrado" && x.Value == dashboard!.CollectedAmount);
        classified.Rows.Should().BeEmpty();
        handler.Requests.Should().Be(1);
        foreach (var expectedRequests in new[] { 2, 3 })
        {
            var fallback = await AskAsync();
            fallback.Mode.Should().Be(AssistantMode.Local);
            fallback.Title.Should().Be("¿Qué quieres consultar?");
            fallback.Metrics.Should().BeEmpty();
            handler.Requests.Should().Be(expectedRequests);
        }

        async Task<AssistantReply> AskAsync()
        {
            using var response = await client.PostAsJsonAsync("/api/assistant/ask", new AssistantRequest(question), Json);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<AssistantReply>(Json))!;
        }
    }

    private sealed class ClassificationHandler(string provider, string host, string question) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            request.RequestUri!.Host.Should().Be(host);
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
            var input = provider == "OpenAI" ? body.GetProperty("input").GetString()
                : body.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString();
            using var context = JsonDocument.Parse(input!);
            context.RootElement.EnumerateObject().Should().ContainSingle().Which.Value.GetString().Should().Be(question);
            if (Requests > 2) throw new HttpRequestException("Proveedor temporalmente inaccesible.");
            const string supported = "Finance";
            var label = Requests == 1 ? supported : "5";
            object output = provider == "OpenAI"
                ? new { output = new[] { new { content = new[] { new { type = "output_text", text = label } } } } }
                : new { candidates = new[] { new { content = new { parts = new[] { new { text = label } } } } } };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(output) };
        }
    }
}
