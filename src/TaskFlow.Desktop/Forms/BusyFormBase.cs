using DevExpress.XtraEditors;

namespace TaskFlow.Desktop.Forms;

/// <summary>
/// Asenkron servis çağrısı yapan formlar için ortak koruma:
/// <list type="bullet">
/// <item>Aynı anda tek işlem: çift tıklama veya Enter tekrarı yeni istek başlatmaz.</item>
/// <item>İşlem sürerken giriş alanları ve düğmeler devre dışıdır.</item>
/// <item>Form kapanınca işlem iptal edilir ve sonrasında kontrollere erişilmez.</item>
/// <item>Beklenmeyen hatalar ham istisna gösterilmeden genel Türkçe mesajla bildirilir.</item>
/// </list>
/// </summary>
public abstract class BusyFormBase : XtraForm
{
    protected const string UnexpectedErrorMessage =
        "Beklenmeyen bir hata oluştu. Lütfen tekrar deneyin; sorun sürerse uygulamayı yeniden başlatın.";

    private readonly CancellationTokenSource _lifetime = new();
    private bool _isBusy;

    protected bool IsBusy => _isBusy;

    /// <summary>Form açık ve kontrollerine güvenle erişilebilir.</summary>
    protected bool IsAlive => !IsDisposed && !Disposing && !_lifetime.IsCancellationRequested;

    /// <summary>İşlem sürerken devre dışı bırakılacak kontrol (genellikle tüm içerik).</summary>
    protected abstract Control BusyContainer { get; }

    protected abstract void ShowError(string message);

    /// <summary>Meşgul görünümünü özelleştirmek için (örneğin düğme metni).</summary>
    protected virtual void OnBusyChanged(bool isBusy)
    {
    }

    /// <summary>
    /// İşlemi tek seferde bir kez çalıştırır. İşlem, bittiğinde odaklanacak kontrolü döndürür (yoksa null).
    /// </summary>
    protected async Task RunExclusiveAsync(Func<CancellationToken, Task<Control?>> operation)
    {
        if (_isBusy || !IsAlive)
        {
            return;
        }

        Control? focusTarget = null;
        SetBusy(true);
        try
        {
            focusTarget = await operation(_lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // Form kapatıldı; sonuç artık gösterilmez.
        }
        catch (Exception)
        {
            if (IsAlive)
            {
                ShowError(UnexpectedErrorMessage);
            }
        }
        finally
        {
            if (IsAlive)
            {
                SetBusy(false);
                focusTarget?.Focus();
            }
            else
            {
                _isBusy = false;
            }
        }
    }

    private void SetBusy(bool isBusy)
    {
        _isBusy = isBusy;
        UseWaitCursor = isBusy;
        BusyContainer.Enabled = !isBusy;
        OnBusyChanged(isBusy);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _lifetime.Cancel();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        }

        base.Dispose(disposing);
    }
}
