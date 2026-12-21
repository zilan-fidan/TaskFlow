namespace TaskFlow.Application.Common;

public enum ServiceResultStatus
{
    Success = 0,
    InvalidInput = 1,

    /// <summary>Kayıt yok veya çağıran kullanıcıya ait değil; iki durum bilerek ayırt edilmez.</summary>
    NotFound = 2
}
