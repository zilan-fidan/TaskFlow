using System.Text.Json;
using System.Text.Json.Nodes;

namespace TaskFlow.Infrastructure.Tests.AI;

/// <summary>Resmî Interaction yanıt biçiminde (steps → model_output → content → text) sahte gövdeler.</summary>
internal static class GeminiResponses
{
    public static string Interaction(string outputText, string status = "completed") => new JsonObject
    {
        ["id"] = "v1_test",
        ["object"] = "interaction",
        ["model"] = "gemini-3.5-flash-lite",
        ["status"] = status,
        ["steps"] = new JsonArray(new JsonObject
        {
            ["type"] = "model_output",
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = outputText })
        }),
        ["usage"] = new JsonObject { ["total_tokens"] = 42 }
    }.ToJsonString();

    public static string Suggestions(params (string Title, string Description, string Priority)[] suggestions) =>
        Interaction(JsonSerializer.Serialize(new
        {
            suggestions = suggestions.Select(s => new { title = s.Title, description = s.Description, priority = s.Priority })
        }));
}
