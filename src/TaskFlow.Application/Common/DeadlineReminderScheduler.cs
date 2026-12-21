using TaskFlow.Application.Exceptions;

namespace TaskFlow.Application.Common;

public enum ReminderCheckStatus
{
    /// <summary>Servis başarıyla çalıştı (yeni bildirim olmayabilir).</summary>
    Succeeded = 0,

    /// <summary>Servis başarısız bir sonuç döndürdü (ör. kullanıcı bulunamadı).</summary>
    Failed = 1,

    /// <summary>Eşzamanlı üretim nedeniyle iki deneme de çakıştı; bir sonraki kontrolde yeniden denenir.</summary>
    DuplicateAfterRetry = 2,

    /// <summary>Beklenmeyen hata; tekrar denenmez, bir sonraki periyotta yeniden kontrol edilir.</summary>
    Error = 3,

    /// <summary>Önceki kontrol sürdüğü için bu kontrol başlatılmadı.</summary>
    Skipped = 4
}

/// <summary>Bir hatırlatma kontrolünün sonucu. <see cref="Exception"/> yalnızca tanılama içindir; kullanıcıya gösterilmez.</summary>
public sealed record ReminderCheckOutcome(
    ReminderCheckStatus Status,
    int CreatedCount,
    int Attempts,
    string? ErrorMessage = null,
    Exception? Exception = null);

/// <summary>
/// Teslim tarihi hatırlatmalarını oturum boyunca periyodik olarak tetikler; hesaplamayı yapmaz.
/// <list type="bullet">
/// <item>İlk kontrol <see cref="Start"/> çağrılınca beklemeden yapılır; sonraki kontroller, bir önceki kontrol
/// bittikten <see cref="Interval"/> sonra başlar. Böylece kontroller hiçbir zaman üst üste binmez.</item>
/// <item><see cref="CheckOnceAsync"/> ayrıca tek uçuşludur: bir kontrol sürerken yapılan çağrı
/// <see cref="ReminderCheckStatus.Skipped"/> döner.</item>
/// <item><see cref="DuplicateDeadlineReminderException"/> durumunda üretim temsilcisi yalnızca bir kez daha çağrılır.
/// Temsilci her çağrıda yeni bir DI scope'u açmalı ve hata yükselmeden önce kapatmalıdır.</item>
/// <item>Diğer hatalar tekrar denenmez; döngü bir sonraki periyotta devam eder.</item>
/// <item><see cref="StopAsync"/> bekleyen gecikmeyi ve süren kontrolü iptal eder; iptal edilen kontrolün sonucu
/// bildirilmez.</item>
/// </list>
/// Sınıf bir senkronizasyon bağlamından başlatılırsa (ör. WinForms UI iş parçacığı) devam kodları ve
/// <c>onCheckCompleted</c> o bağlamda çalışır; ağır işi üretim temsilcisi arka plana taşımalıdır.
/// </summary>
public sealed class DeadlineReminderScheduler : IAsyncDisposable
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(60);

    private readonly Func<CancellationToken, Task<ServiceResult<int>>> _generateInNewScope;
    private readonly Action<ReminderCheckOutcome>? _onCheckCompleted;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;
    private int _checkRunning;
    private bool _disposed;

    /// <param name="generateInNewScope">Her çağrıda yeni bir scope'ta IDeadlineReminderService.GenerateAsync çalıştırır.</param>
    /// <param name="onCheckCompleted">Periyodik kontrol tamamlanınca çağrılır (iptal edilen kontroller hariç).</param>
    /// <param name="interval">Kontroller arası bekleme; varsayılan 60 saniye.</param>
    /// <param name="delay">Test için değiştirilebilen bekleme işlevi; varsayılan <see cref="Task.Delay(TimeSpan, CancellationToken)"/>.</param>
    public DeadlineReminderScheduler(
        Func<CancellationToken, Task<ServiceResult<int>>> generateInNewScope,
        Action<ReminderCheckOutcome>? onCheckCompleted = null,
        TimeSpan? interval = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _generateInNewScope = generateInNewScope ?? throw new ArgumentNullException(nameof(generateInNewScope));
        _onCheckCompleted = onCheckCompleted;
        Interval = interval ?? DefaultInterval;
        if (Interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(interval), "Aralık pozitif olmalıdır.");
        }

        _delay = delay ?? Task.Delay;
    }

    public TimeSpan Interval { get; }

    public bool IsStarted => _loop is not null;

    public bool IsStopped => _stop.IsCancellationRequested;

    /// <summary>Periyodik döngüyü başlatır; tekrar çağrılırsa etkisizdir.</summary>
    /// <exception cref="ObjectDisposedException">Zamanlayıcı kapatıldıysa.</exception>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed || _stop.IsCancellationRequested, this);
        _loop ??= RunLoopAsync(_stop.Token);
    }

    /// <summary>Döngüyü durdurur ve bitmesini bekler. Birden çok kez çağrılabilir.</summary>
    public async Task StopAsync()
    {
        if (!_stop.IsCancellationRequested)
        {
            _stop.Cancel();
        }

        if (_loop is { } loop)
        {
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Beklenen durum: döngü iptal edildi.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAsync().ConfigureAwait(false);
        _stop.Dispose();
    }

    /// <summary>Tek bir kontrol yapar; başka bir kontrol sürüyorsa beklemeden <see cref="ReminderCheckStatus.Skipped"/> döner.</summary>
    /// <exception cref="OperationCanceledException">Kontrol iptal edildiyse.</exception>
    public async Task<ReminderCheckOutcome> CheckOnceAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.CompareExchange(ref _checkRunning, 1, 0) != 0)
        {
            return new ReminderCheckOutcome(ReminderCheckStatus.Skipped, 0, 0);
        }

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
            return await RunWithRetryAsync(_generateInNewScope, linked.Token);
        }
        finally
        {
            Volatile.Write(ref _checkRunning, 0);
        }
    }

    /// <summary>
    /// Üretimi çalıştırır; <see cref="DuplicateDeadlineReminderException"/> olursa yalnızca bir kez, yeni bir
    /// çağrıyla (dolayısıyla yeni scope ile) tekrar dener. İptal dışındaki hiçbir hata dışarı sızmaz.
    /// </summary>
    public static async Task<ReminderCheckOutcome> RunWithRetryAsync(
        Func<CancellationToken, Task<ServiceResult<int>>> generateInNewScope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(generateInNewScope);
        const int maxAttempts = 2;

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var result = await generateInNewScope(cancellationToken);
                return result.IsSuccess
                    ? new ReminderCheckOutcome(ReminderCheckStatus.Succeeded, result.Value, attempt)
                    : new ReminderCheckOutcome(ReminderCheckStatus.Failed, 0, attempt, result.ErrorMessage);
            }
            catch (DuplicateDeadlineReminderException ex)
            {
                if (attempt >= maxAttempts)
                {
                    return new ReminderCheckOutcome(ReminderCheckStatus.DuplicateAfterRetry, 0, attempt, Exception: ex);
                }

                // Başarısız scope temsilci içinde kapatıldı; döngü yeni bir çağrıyla tekrar dener.
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new ReminderCheckOutcome(ReminderCheckStatus.Error, 0, attempt, Exception: ex);
            }
        }
    }

    private async Task RunLoopAsync(CancellationToken token)
    {
        // Start() çağıranı bekletmemek için ilk adımdan önce verim verilmez; ilk kontrol hemen başlar.
        while (!token.IsCancellationRequested)
        {
            ReminderCheckOutcome outcome;
            try
            {
                outcome = await CheckOnceAsync(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }

            if (token.IsCancellationRequested)
            {
                return; // Durdurulduktan sonra sonuç bildirilmez.
            }

            if (outcome.Status != ReminderCheckStatus.Skipped)
            {
                try
                {
                    _onCheckCompleted?.Invoke(outcome);
                }
                catch (Exception)
                {
                    // Bildirim işleyicisindeki hata döngüyü durdurmaz.
                }
            }

            try
            {
                await _delay(Interval, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
        }
    }
}
