namespace TaskFlow.Application.Common;

/// <summary>
/// Değer döndürmeyen servis işlemlerinin sonucu (örneğin silme).
/// Beklenmeyen hatalar sonuç olarak değil, istisna olarak iletilir.
/// </summary>
public sealed class ServiceResult
{
    private ServiceResult(ServiceResultStatus status, string? errorMessage)
    {
        Status = status;
        ErrorMessage = errorMessage;
    }

    public ServiceResultStatus Status { get; }
    public string? ErrorMessage { get; }
    public bool IsSuccess => Status == ServiceResultStatus.Success;

    public static ServiceResult Success() => new(ServiceResultStatus.Success, null);

    public static ServiceResult InvalidInput(string errorMessage) =>
        new(ServiceResultStatus.InvalidInput, errorMessage);

    public static ServiceResult NotFound(string errorMessage) =>
        new(ServiceResultStatus.NotFound, errorMessage);
}

/// <summary>
/// Değer döndüren servis işlemlerinin genel sonucu. Başarılı sonuçta <see cref="Value"/> doludur;
/// diğer durumlarda <see cref="ErrorMessage"/> kullanıcıya gösterilebilecek genel bir mesaj içerir.
/// Beklenmeyen hatalar sonuç olarak değil, istisna olarak iletilir.
/// </summary>
public sealed class ServiceResult<T>
{
    private ServiceResult(ServiceResultStatus status, T? value, string? errorMessage)
    {
        Status = status;
        Value = value;
        ErrorMessage = errorMessage;
    }

    public ServiceResultStatus Status { get; }
    public T? Value { get; }
    public string? ErrorMessage { get; }
    public bool IsSuccess => Status == ServiceResultStatus.Success;

    public static ServiceResult<T> Success(T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new ServiceResult<T>(ServiceResultStatus.Success, value, null);
    }

    public static ServiceResult<T> InvalidInput(string errorMessage) =>
        new(ServiceResultStatus.InvalidInput, default, errorMessage);

    public static ServiceResult<T> NotFound(string errorMessage) =>
        new(ServiceResultStatus.NotFound, default, errorMessage);
}
