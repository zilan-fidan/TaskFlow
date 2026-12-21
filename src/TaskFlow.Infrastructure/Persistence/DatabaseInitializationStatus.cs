namespace TaskFlow.Infrastructure.Persistence;

public enum DatabaseInitializationStatus
{
    Success = 0,

    /// <summary>Veritabanı yolu geçersiz (örneğin hatalı TASKFLOW_DB_PATH).</summary>
    InvalidPath = 1,

    /// <summary>Dosya veya klasöre erişim izni yok ya da dosya açılamıyor.</summary>
    AccessDenied = 2,

    /// <summary>Veritabanı başka bir işlem tarafından kilitli.</summary>
    Locked = 3,

    /// <summary>Dosya geçerli bir SQLite veritabanı değil veya bozuk.</summary>
    Corrupt = 4,

    /// <summary>Diskte yer yok.</summary>
    DiskFull = 5,

    /// <summary>Sınıflandırılamayan SQLite hatası.</summary>
    DatabaseError = 6
}
