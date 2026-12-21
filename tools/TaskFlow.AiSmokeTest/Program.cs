// TaskFlow AI smoke test: GeminiTaskSuggestionProvider'ın gerçek Gemini API bağlantısını elle doğrulamak içindir.
// Yalnızca bu araç elle çalıştırıldığında gerçek API isteği gönderilir; otomatik testler bu projeyi kullanmaz.
//
// Kullanım:
//   export GEMINI_API_KEY=...            (anahtar yalnızca ortam değişkeninden okunur)
//   export TASKFLOW_GEMINI_MODEL=...     (isteğe bağlı; varsayılan gemini-3.5-flash-lite)
//   dotnet run --project tools/TaskFlow.AiSmokeTest
//
// Anahtar, istek içeriği ve ham API yanıtı ekrana yazılmaz. Veritabanı kullanılmaz.

using TaskFlow.AiSmokeTest;
using TaskFlow.Application.DTOs.AI;
using TaskFlow.Application.Services;
using TaskFlow.Domain.Entities;
using TaskFlow.Infrastructure.AI;

// Yapay test verisi: kişisel bilgi içermez. Kimlikler yalnızca bellekte sahiplik kontrolü içindir, API'ye gönderilmez.
var ownerId = Guid.CreateVersion7();
var project = new Project(ownerId, "Kütüphane yönetim sistemi", "Kitap kayıt ve ödünç işlemleri");
var request = new GenerateTaskSuggestionsRequest(project.Id, "Uygulamanın temel modüllerini planla", Count: 3);

var options = GeminiOptions.FromEnvironment();
Console.WriteLine("TaskFlow AI smoke test");
Console.WriteLine($"Model: {options.Model}");
Console.WriteLine($"API anahtarı: {(options.IsConfigured ? "tanımlı" : "tanımlı değil")}");
Console.WriteLine();

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};

using var httpClient = new HttpClient();
var provider = new GeminiTaskSuggestionProvider(httpClient, options);
var service = new AiTaskSuggestionService(new InMemoryProjectRepository(project), provider);

TaskSuggestionResult result;
try
{
    result = await service.GenerateSuggestionsAsync(ownerId, request, cancellation.Token);
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    Console.WriteLine("İşlem kullanıcı tarafından iptal edildi.");
    return 2;
}

if (!result.IsSuccess)
{
    Console.WriteLine($"Durum: {result.Status}");
    Console.WriteLine($"Hata: {result.ErrorMessage}");
    return 1;
}

Console.WriteLine($"Durum: {result.Status} ({result.Suggestions.Count} öneri)");
for (var i = 0; i < result.Suggestions.Count; i++)
{
    var suggestion = result.Suggestions[i];
    Console.WriteLine();
    Console.WriteLine($"{i + 1}. {ConsoleText.Safe(suggestion.Title)}");
    Console.WriteLine($"   Öncelik  : {suggestion.Priority}");
    Console.WriteLine($"   Açıklama : {ConsoleText.Safe(suggestion.Description) ?? "(yok)"}");
}

return 0;
