namespace TaskFlow.AiSmokeTest;

/// <summary>
/// AI metni güvenilir değildir: terminal kaçış dizileri gibi kontrol karakterleri ekrana yazılmadan önce
/// boşlukla değiştirilir ve satır sonları girintili devam satırına çevrilir.
/// </summary>
internal static class ConsoleText
{
    public static string? Safe(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var normalized = text.Replace("\r\n", "\n");
        var chars = normalized.Select(c => c == '\n' || !char.IsControl(c) ? c : ' ').ToArray();
        return new string(chars).Replace("\n", Environment.NewLine + "              ");
    }
}
