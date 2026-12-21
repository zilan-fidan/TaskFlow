using TaskFlow.Application.Common;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Desktop.Ui;
using TaskFlow.Infrastructure.DependencyInjection;

namespace TaskFlow.Desktop.Session;

/// <summary>
/// Oturum ömrüne bağlı bildirim koordinatörü: teslim tarihi hatırlatmalarını periyodik olarak tetikler ve
/// okunmamış bildirim sayısını tutar. Ana pencereyle birlikte oluşturulur ve çıkış yapıldığında veya uygulama
/// kapanırken <see cref="Dispose"/> ile durdurulur.
/// <list type="bullet">
/// <item>Hatırlatma hesabını IDeadlineReminderService yapar; her kontrol yeni bir DI scope'unda ve arka planda
/// çalışır (<see cref="DeadlineReminderScheduler"/>: ilk kontrol hemen, sonra 60 saniyede bir, üst üste binmeden,
/// çakışmada tek tekrar).</item>
/// <item>Sayaç sorguları birleştirilir: sorgu sürerken gelen istekler tek bir ek sorguya dönüşür.</item>
/// <item>Kullanıcı kimliği oluşturulurken sabitlenir; oturum değiştiyse veya koordinatör kapatıldıysa gelen
/// sonuçlar yok sayılır ve olay yayımlanmaz.</item>
/// </list>
/// Tüm üyeler UI iş parçacığından kullanılır; olaylar UI iş parçacığında yayımlanır.
/// </summary>
public sealed class NotificationCenter : IDisposable
{
    private readonly ScopedOperationRunner _operations;
    private readonly CurrentUserSession _session;
    private readonly Guid _ownerId;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DeadlineReminderScheduler _scheduler;
    private bool _countQueryRunning;
    private bool _countQueryPending;
    private bool _disposed;

    public NotificationCenter(ScopedOperationRunner operations, CurrentUserSession session)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _ownerId = session.RequireUser().Id;

        var ownerId = _ownerId;
        _scheduler = new DeadlineReminderScheduler(
            token => _operations.RunInBackgroundAsync<IDeadlineReminderService, ServiceResult<int>>(
                (reminders, ct) => reminders.GenerateAsync(ownerId, ct),
                token),
            OnReminderCheckCompleted);
    }

    /// <summary>Son bilinen okunmamış bildirim sayısı; henüz alınmadıysa null.</summary>
    public int? UnreadCount { get; private set; }

    /// <summary>Okunmamış sayısı değişti.</summary>
    public event EventHandler? UnreadCountChanged;

    /// <summary>Yeni bildirim oluşmuş olabilir (hatırlatma üretildi veya Kanban'da durum değişti).</summary>
    public event EventHandler? NotificationsChanged;

    /// <summary>Koordinatör açık ve hâlâ aynı kullanıcının oturumunda.</summary>
    private bool IsCurrent => !_disposed && !_lifetime.IsCancellationRequested && _session.User?.Id == _ownerId;

    /// <summary>Hatırlatma zamanlayıcısını başlatır (ilk kontrol hemen yapılır) ve sayacı yükler.</summary>
    public void Start()
    {
        if (!IsCurrent || _scheduler.IsStarted)
        {
            return;
        }

        RequestUnreadCountRefresh();
        _scheduler.Start();
    }

    /// <summary>
    /// Arayüzde bildirim üreten bir işlem tamamlandığında çağrılır (ör. Kanban'da durum değişikliği; bildirimi
    /// servis oluşturur). Açık bildirim ekranı yenilenir ve sayaç güncellenir.
    /// </summary>
    public void NotifyNotificationsChanged()
    {
        if (!IsCurrent)
        {
            return;
        }

        NotificationsChanged?.Invoke(this, EventArgs.Empty);
        RequestUnreadCountRefresh();
    }

    /// <summary>Okunmamış sayısını yeniler; bir sorgu sürüyorsa en fazla bir ek sorgu sıraya alınır.</summary>
    public void RequestUnreadCountRefresh()
    {
        if (!IsCurrent)
        {
            return;
        }

        if (_countQueryRunning)
        {
            _countQueryPending = true;
            return;
        }

        _ = RefreshUnreadCountAsync();
    }

    private async Task RefreshUnreadCountAsync()
    {
        _countQueryRunning = true;
        try
        {
            do
            {
                _countQueryPending = false;
                var ownerId = _ownerId;
                var result = await _operations.RunInBackgroundAsync<INotificationService, ServiceResult<int>>(
                    (notifications, ct) => notifications.GetUnreadCountAsync(ownerId, ct),
                    _lifetime.Token);

                if (!IsCurrent)
                {
                    return;
                }

                if (result.IsSuccess && result.Value != UnreadCount)
                {
                    UnreadCount = result.Value;
                    UnreadCountChanged?.Invoke(this, EventArgs.Empty);
                }
            }
            while (_countQueryPending && IsCurrent);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // Oturum kapandı.
        }
        catch (Exception)
        {
            // Sayaç ikincil bilgidir: hata penceresi gösterilmez, sonraki kontrolde yeniden denenir.
        }
        finally
        {
            _countQueryRunning = false;
        }
    }

    private void OnReminderCheckCompleted(ReminderCheckOutcome outcome)
    {
        if (!IsCurrent)
        {
            return;
        }

        // Hatalar kullanıcıya pencereyle gösterilmez; zamanlayıcı bir sonraki periyotta tekrar dener.
        if (outcome is { Status: ReminderCheckStatus.Succeeded, CreatedCount: > 0 })
        {
            NotificationsChanged?.Invoke(this, EventArgs.Empty);
        }

        RequestUnreadCountRefresh();
    }

    /// <summary>
    /// Zamanlayıcıyı durdurur, bekleyen sorguları iptal eder ve olay abonelerini bırakır. Arka plandaki işlemler
    /// iptal token'ını gözlemleyerek sonlanır; dönen sonuçlar yok sayılır.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnreadCountChanged = null;
        NotificationsChanged = null;
        _lifetime.Cancel();

        // Döngü iptal edildi; bitişi beklenmeden kaynaklar arka planda temizlenir.
        _ = DisposeAsyncCore();
    }

    private async Task DisposeAsyncCore()
    {
        try
        {
            await _scheduler.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Kapanış sırasında temizlik hatası yok sayılır.
        }
        finally
        {
            _lifetime.Dispose();
        }
    }
}
