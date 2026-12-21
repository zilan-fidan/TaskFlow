namespace TaskFlow.Infrastructure.AI;

/// <summary>
/// Gemini ayarları. API anahtarı yalnızca <c>GEMINI_API_KEY</c> ortam değişkeninden okunur, repoda tutulmaz.
/// Anahtarın ToString çıktısına sızmaması için record yerine sınıf kullanılır.
/// </summary>
public sealed class GeminiOptions
{
    public const string ApiKeyVariable = "GEMINI_API_KEY";
    public const string ModelVariable = "TASKFLOW_GEMINI_MODEL";
    public const string DefaultModel = "gemini-3.5-flash-lite";
    public static readonly Uri DefaultEndpoint = new("https://generativelanguage.googleapis.com/v1beta/interactions");
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    public GeminiOptions(string? apiKey, string? model = null, TimeSpan? timeout = null, Uri? endpoint = null)
    {
        var requestTimeout = timeout ?? DefaultTimeout;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(requestTimeout, TimeSpan.Zero, nameof(timeout));

        ApiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();
        Model = string.IsNullOrWhiteSpace(model) ? DefaultModel : model.Trim();
        Timeout = requestTimeout;
        Endpoint = endpoint ?? DefaultEndpoint;
    }

    /// <summary>Yoksa null. Asla loglanmamalı veya kullanıcıya gösterilmemelidir.</summary>
    public string? ApiKey { get; }

    public string Model { get; }
    public TimeSpan Timeout { get; }
    public Uri Endpoint { get; }

    /// <summary>Anahtar var ve header değeri olarak güvenli (boşluk veya kontrol karakteri içermiyor).</summary>
    public bool IsConfigured => ApiKey is not null && !ApiKey.Any(c => char.IsWhiteSpace(c) || char.IsControl(c));

    /// <summary>
    /// <c>GEMINI_API_KEY</c> ve <c>TASKFLOW_GEMINI_MODEL</c> değişkenlerinden okur; model boşsa
    /// <see cref="DefaultModel"/> kullanılır. Testler için <paramref name="getVariable"/> verilebilir.
    /// </summary>
    public static GeminiOptions FromEnvironment(Func<string, string?>? getVariable = null)
    {
        getVariable ??= Environment.GetEnvironmentVariable;
        return new GeminiOptions(getVariable(ApiKeyVariable), getVariable(ModelVariable));
    }

    public override string ToString() =>
        $"{nameof(GeminiOptions)} {{ Model = {Model}, IsConfigured = {IsConfigured} }}";
}
