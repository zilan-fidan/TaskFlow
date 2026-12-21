namespace TaskFlow.Infrastructure.Persistence;

/// <summary>
/// Veritabanı başlatma sonucu. <see cref="ErrorMessage"/> kullanıcıya gösterilebilir; SQL, istisna mesajı
/// veya yığın izi içermez.
/// </summary>
public sealed class DatabaseInitializationResult
{
    private DatabaseInitializationResult(DatabaseInitializationStatus status, string? errorMessage)
    {
        Status = status;
        ErrorMessage = errorMessage;
    }

    public DatabaseInitializationStatus Status { get; }
    public string? ErrorMessage { get; }
    public bool IsSuccess => Status == DatabaseInitializationStatus.Success;

    public static DatabaseInitializationResult Success() => new(DatabaseInitializationStatus.Success, null);

    public static DatabaseInitializationResult Failure(DatabaseInitializationStatus status)
    {
        if (status == DatabaseInitializationStatus.Success || !Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Hata sonucu için geçersiz durum.");
        }

        return new DatabaseInitializationResult(status, MessageFor(status));
    }

    private static string MessageFor(DatabaseInitializationStatus status) => status switch
    {
        DatabaseInitializationStatus.InvalidPath =>
            $"Veritabanı konumu geçersiz. {TaskFlowDatabasePath.EnvironmentVariableName} ortam değişkenini kontrol edin.",
        DatabaseInitializationStatus.AccessDenied =>
            $"Veritabanı dosyasına erişilemedi. Klasör izinlerini kontrol edin veya {TaskFlowDatabasePath.EnvironmentVariableName} ile farklı bir konum belirtin.",
        DatabaseInitializationStatus.Locked =>
            "Veritabanı başka bir işlem tarafından kullanılıyor. TaskFlow'un başka bir kopyası açıksa kapatıp tekrar deneyin.",
        DatabaseInitializationStatus.Corrupt =>
            "Veritabanı dosyası okunamadı veya bozuk. Dosyayı yedekleyip uygulamayı yeniden başlatın.",
        DatabaseInitializationStatus.DiskFull =>
            "Diskte yeterli boş alan yok. Yer açıp uygulamayı yeniden başlatın.",
        _ => "Veritabanı başlatılamadı. Lütfen uygulamayı yeniden başlatın."
    };
}
