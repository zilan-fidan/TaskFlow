using System.Net;
using System.Text;
using System.Text.Json;
using TaskFlow.Application.DTOs.AI;
using TaskFlow.Application.Interfaces.AI;
using TaskFlow.Infrastructure.AI;
using TaskFlow.Infrastructure.Tests.TestDoubles;

namespace TaskFlow.Infrastructure.Tests.AI;

public class GeminiTaskSuggestionProviderTests
{
    private const string FakeApiKey = "test-key-not-real-123";

    private static readonly TaskSuggestionPrompt Prompt =
        new("Web Sitesi Yenileme", "Kurumsal sitenin yeniden tasarımı", "Lansmana hazırlık görevleri çıkar", 3);

    private static GeminiTaskSuggestionProvider CreateProvider(
        StubHttpMessageHandler handler,
        string? apiKey = FakeApiKey,
        string? model = null,
        TimeSpan? timeout = null) =>
        new(new HttpClient(handler), new GeminiOptions(apiKey, model, timeout));

    // Successful suggestion

    [Fact]
    public async Task GenerateAsync_SuccessfulResponse_ReturnsParsedSuggestions()
    {
        // Arrange
        var handler = StubHttpMessageHandler.Returning(HttpStatusCode.OK, GeminiResponses.Suggestions(
            ("Tasarım taslaklarını hazırla", "Ana sayfa ve ürün sayfası için taslak oluştur.", "High"),
            ("İçerikleri güncelle", "Eski metinleri gözden geçir.", "Medium")));
        var provider = CreateProvider(handler);

        // Act
        var result = await provider.GenerateAsync(Prompt);

        // Assert
        Assert.Equal(TaskSuggestionStatus.Success, result.Status);
        Assert.Equal(
            [
                new RawTaskSuggestion("Tasarım taslaklarını hazırla", "Ana sayfa ve ürün sayfası için taslak oluştur.", "High"),
                new RawTaskSuggestion("İçerikleri güncelle", "Eski metinleri gözden geçir.", "Medium")
            ],
            result.Suggestions);
    }

    [Fact]
    public async Task GenerateAsync_SendsDocumentedStatelessStructuredRequest()
    {
        // Arrange
        var handler = StubHttpMessageHandler.Returning(HttpStatusCode.OK, GeminiResponses.Suggestions(("Görev", "Açıklama", "Low")));
        var provider = CreateProvider(handler);

        // Act
        await provider.GenerateAsync(Prompt);

        // Assert
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(new Uri("https://generativelanguage.googleapis.com/v1beta/interactions"), request.Uri);
        Assert.Equal(FakeApiKey, request.Headers["x-goog-api-key"]);
        Assert.False(request.Headers.ContainsKey("Authorization"));
        Assert.DoesNotContain(FakeApiKey, request.Uri!.ToString());
        Assert.DoesNotContain(FakeApiKey, request.Body);
        Assert.Equal("application/json", request.ContentType);

        using var body = JsonDocument.Parse(request.Body!);
        var root = body.RootElement;
        Assert.Equal("gemini-3.5-flash-lite", root.GetProperty("model").GetString());
        Assert.False(root.GetProperty("store").GetBoolean());
        Assert.Contains("Türkçe", root.GetProperty("system_instruction").GetString());

        var format = root.GetProperty("response_format");
        Assert.Equal("text", format.GetProperty("type").GetString());
        Assert.Equal("application/json", format.GetProperty("mime_type").GetString());
        var suggestionsSchema = format.GetProperty("schema").GetProperty("properties").GetProperty("suggestions");
        Assert.Equal(3, suggestionsSchema.GetProperty("maxItems").GetInt32());
        var priorityEnum = suggestionsSchema.GetProperty("items").GetProperty("properties").GetProperty("priority").GetProperty("enum");
        Assert.Equal(["Low", "Medium", "High"], priorityEnum.EnumerateArray().Select(e => e.GetString()));

        var input = root.GetProperty("input").GetString()!;
        Assert.Contains("Web Sitesi Yenileme", input);
        Assert.Contains("Kurumsal sitenin yeniden tasarımı", input);
        Assert.Contains("Lansmana hazırlık görevleri çıkar", input);
        Assert.Contains("\"oneri_sayisi\":3", input);
    }

    [Fact]
    public async Task GenerateAsync_UsesConfiguredModel()
    {
        // Arrange
        var handler = StubHttpMessageHandler.Returning(HttpStatusCode.OK, GeminiResponses.Suggestions(("Görev", "Açıklama", "Low")));
        var provider = CreateProvider(handler, model: "gemini-3.6-flash");

        // Act
        await provider.GenerateAsync(Prompt);

        // Assert
        using var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body!);
        Assert.Equal("gemini-3.6-flash", body.RootElement.GetProperty("model").GetString());
    }

    // Configuration

    [Fact]
    public void FromEnvironment_ReadsKeyAndModelVariables()
    {
        // Arrange
        var variables = new Dictionary<string, string?>
        {
            ["GEMINI_API_KEY"] = $"  {FakeApiKey}  ",
            ["TASKFLOW_GEMINI_MODEL"] = " gemini-3.6-flash "
        };

        // Act
        var options = GeminiOptions.FromEnvironment(name => variables.GetValueOrDefault(name));

        // Assert
        Assert.True(options.IsConfigured);
        Assert.Equal(FakeApiKey, options.ApiKey);
        Assert.Equal("gemini-3.6-flash", options.Model);
        Assert.DoesNotContain(FakeApiKey, options.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FromEnvironment_WithoutModel_UsesDefaultModel(string? model)
    {
        // Act
        var options = GeminiOptions.FromEnvironment(name => name == "TASKFLOW_GEMINI_MODEL" ? model : null);

        // Assert
        Assert.Equal("gemini-3.5-flash-lite", options.Model);
        Assert.False(options.IsConfigured);
    }

    // Missing API key

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("key with spaces")]
    [InlineData("key\r\nX-Injected: 1")]
    public async Task GenerateAsync_WithoutUsableApiKey_ReturnsNotConfiguredWithoutHttpCall(string? apiKey)
    {
        // Arrange
        var handler = StubHttpMessageHandler.Returning(HttpStatusCode.OK);
        var provider = CreateProvider(handler, apiKey);

        // Act
        var result = await provider.GenerateAsync(Prompt);

        // Assert
        Assert.Equal(TaskSuggestionStatus.NotConfigured, result.Status);
        Assert.Empty(result.Suggestions);
        Assert.Empty(handler.Requests);
    }

    // HTTP errors

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, TaskSuggestionStatus.AuthenticationFailed)]
    [InlineData(HttpStatusCode.Forbidden, TaskSuggestionStatus.AuthenticationFailed)]
    [InlineData(HttpStatusCode.TooManyRequests, TaskSuggestionStatus.QuotaExceeded)]
    [InlineData(HttpStatusCode.RequestTimeout, TaskSuggestionStatus.Timeout)]
    [InlineData(HttpStatusCode.GatewayTimeout, TaskSuggestionStatus.Timeout)]
    [InlineData(HttpStatusCode.InternalServerError, TaskSuggestionStatus.ServiceUnavailable)]
    [InlineData(HttpStatusCode.ServiceUnavailable, TaskSuggestionStatus.ServiceUnavailable)]
    [InlineData(HttpStatusCode.BadRequest, TaskSuggestionStatus.RequestRejected)]
    [InlineData(HttpStatusCode.NotFound, TaskSuggestionStatus.RequestRejected)]
    public async Task GenerateAsync_ErrorStatusCode_MapsToSafeStatus(HttpStatusCode statusCode, TaskSuggestionStatus expected)
    {
        // Arrange
        var handler = StubHttpMessageHandler.Returning(statusCode, """{"error":{"code":429,"message":"ham hata ayrıntısı"}}""");
        var provider = CreateProvider(handler);

        // Act
        var result = await provider.GenerateAsync(Prompt);

        // Assert
        Assert.Equal(expected, result.Status);
        Assert.Empty(result.Suggestions);
    }

    // Connection failures and timeouts

    [Fact]
    public async Task GenerateAsync_ConnectionFailure_ReturnsNetworkError()
    {
        // Arrange
        var handler = StubHttpMessageHandler.Throwing(new HttpRequestException("Bağlantı reddedildi"));
        var provider = CreateProvider(handler);

        // Act
        var result = await provider.GenerateAsync(Prompt);

        // Assert
        Assert.Equal(TaskSuggestionStatus.NetworkError, result.Status);
    }

    [Fact]
    public async Task GenerateAsync_SlowResponse_ReturnsTimeout()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var provider = CreateProvider(handler, timeout: TimeSpan.FromMilliseconds(50));

        // Act
        var result = await provider.GenerateAsync(Prompt);

        // Assert
        Assert.Equal(TaskSuggestionStatus.Timeout, result.Status);
    }

    [Fact]
    public async Task GenerateAsync_HttpClientTimeout_ReturnsTimeout()
    {
        // Arrange: HttpClient.Timeout aşıldığında fırlatılan istisna biçimi.
        var handler = StubHttpMessageHandler.Throwing(new TaskCanceledException("timeout", new TimeoutException()));
        var provider = CreateProvider(handler);

        // Act
        var result = await provider.GenerateAsync(Prompt);

        // Assert
        Assert.Equal(TaskSuggestionStatus.Timeout, result.Status);
    }

    [Fact]
    public async Task GenerateAsync_CallerCancelsDuringRequest_ThrowsOperationCanceled()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var handler = new StubHttpMessageHandler(async (_, token) =>
        {
            await cancellation.CancelAsync();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var provider = CreateProvider(handler);

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.GenerateAsync(Prompt, cancellation.Token));
    }

    [Fact]
    public async Task GenerateAsync_AlreadyCanceled_ThrowsWithoutHttpCall()
    {
        // Arrange
        var handler = StubHttpMessageHandler.Returning(HttpStatusCode.OK);
        var provider = CreateProvider(handler);

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => provider.GenerateAsync(Prompt, new CancellationToken(canceled: true)));
        Assert.Empty(handler.Requests);
    }

    // Invalid responses

    public static TheoryData<string> InvalidBodies => new()
    {
        "bu JSON değil",
        "[]",
        "{}",
        """{"status":"completed","steps":"metin"}""",
        """{"status":"completed","steps":[{"type":"thought","content":[{"type":"text","text":"{}"}]}]}""",
        GeminiResponses.Interaction("öneriler: 1) ..."),
        GeminiResponses.Interaction("""{"ideas":[]}"""),
        GeminiResponses.Interaction("""{"suggestions":"tek metin"}"""),
        GeminiResponses.Interaction("""["dizi"]"""),
        GeminiResponses.Interaction("   "),
        GeminiResponses.Interaction("""{"suggestions":[]}""", status: "incomplete"),
        GeminiResponses.Interaction("""{"suggestions":[{"title":"Yarım""", status: "incomplete")
    };

    [Theory]
    [MemberData(nameof(InvalidBodies))]
    public async Task GenerateAsync_InvalidResponse_ReturnsInvalidResponse(string body)
    {
        // Arrange
        var provider = CreateProvider(StubHttpMessageHandler.Returning(HttpStatusCode.OK, body));

        // Act
        var result = await provider.GenerateAsync(Prompt);

        // Assert
        Assert.Equal(TaskSuggestionStatus.InvalidResponse, result.Status);
        Assert.Empty(result.Suggestions);
    }

    [Fact]
    public async Task GenerateAsync_FailedInteraction_ReturnsServiceUnavailable()
    {
        // Arrange
        var provider = CreateProvider(StubHttpMessageHandler.Returning(
            HttpStatusCode.OK, GeminiResponses.Interaction("{}", status: "failed")));

        // Act
        var result = await provider.GenerateAsync(Prompt);

        // Assert
        Assert.Equal(TaskSuggestionStatus.ServiceUnavailable, result.Status);
    }

    [Fact]
    public async Task GenerateAsync_OversizedResponse_ReturnsInvalidResponse()
    {
        // Arrange
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new MemoryStream(new byte[GeminiTaskSuggestionProvider.MaxResponseBytes + 1]))
        }));
        var provider = CreateProvider(handler);

        // Act
        var result = await provider.GenerateAsync(Prompt);

        // Assert
        Assert.Equal(TaskSuggestionStatus.InvalidResponse, result.Status);
    }

    [Fact]
    public async Task GenerateAsync_WrongFieldTypes_ReturnsNullFieldsForServiceValidation()
    {
        // Arrange
        var text = """{"suggestions":[{"title":42,"description":null,"priority":["High"]},"metin",{"title":"Geçerli","description":"A","priority":"Low"}]}""";
        var provider = CreateProvider(StubHttpMessageHandler.Returning(HttpStatusCode.OK, GeminiResponses.Interaction(text)));

        // Act
        var result = await provider.GenerateAsync(Prompt);

        // Assert
        Assert.Equal(TaskSuggestionStatus.Success, result.Status);
        Assert.Equal(
            [
                new RawTaskSuggestion(null, null, null),
                new RawTaskSuggestion(null, null, null),
                new RawTaskSuggestion("Geçerli", "A", "Low")
            ],
            result.Suggestions);
    }

    [Fact]
    public async Task GenerateAsync_TextSplitAcrossParts_IsConcatenatedAndRawCountIsCapped()
    {
        // Arrange: metin iki parçaya bölünmüş; 12 öneri var.
        var json = JsonSerializer.Serialize(new
        {
            suggestions = Enumerable.Range(1, 12).Select(i => new { title = $"Görev {i}", description = "A", priority = "Low" })
        });
        var half = json.Length / 2;
        var body = $$"""
            {"status":"completed","steps":[{"type":"model_output","content":[
              {"type":"text","text":{{JsonSerializer.Serialize(json[..half])}}},
              {"type":"text","text":{{JsonSerializer.Serialize(json[half..])}}}]}]}
            """;
        var provider = CreateProvider(new StubHttpMessageHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8) })));

        // Act
        var result = await provider.GenerateAsync(Prompt);

        // Assert
        Assert.Equal(TaskSuggestionStatus.Success, result.Status);
        Assert.Equal(GeminiTaskSuggestionProvider.MaxRawSuggestions, result.Suggestions.Count);
        Assert.Equal("Görev 1", result.Suggestions[0].Title);
    }
}
