namespace TaskFlow.Application.DTOs.AI;

public enum TaskSuggestionStatus
{
    Success = 0,
    InvalidInput = 1,

    /// <summary>Proje yok veya çağıran kullanıcıya ait değil; iki durum bilerek ayırt edilmez.</summary>
    NotFound = 2,

    /// <summary>Yapay zekâ sağlayıcısı yapılandırılmamış (örneğin API anahtarı yok).</summary>
    NotConfigured = 3,

    /// <summary>API anahtarı geçersiz veya yetkisiz.</summary>
    AuthenticationFailed = 4,

    /// <summary>Kota veya istek hızı sınırı aşıldı.</summary>
    QuotaExceeded = 5,

    Timeout = 6,
    NetworkError = 7,

    /// <summary>Sağlayıcı geçici olarak kullanılamıyor (5xx).</summary>
    ServiceUnavailable = 8,

    /// <summary>Sağlayıcı isteği reddetti (örneğin geçersiz model adı).</summary>
    RequestRejected = 9,

    /// <summary>Yanıt beklenen biçimde değil veya geçerli öneri içermiyor.</summary>
    InvalidResponse = 10
}
