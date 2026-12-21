using DevExpress.XtraEditors;
using TaskFlow.Desktop.Session;
using TaskFlow.Infrastructure.DependencyInjection;

namespace TaskFlow.Desktop;

/// <summary>
/// Geçici ana form (DevExpress XtraForm; tema <see cref="DesktopTheme"/> ile uygulanır). Oturum açılmadan
/// oluşturulamaz. Kalıcı DbContext veya servis tutmaz; her kullanıcı işlemi
/// <see cref="ScopedOperationRunner"/> ile kendi DI scope'unda çalıştırılacaktır.
/// </summary>
public sealed class MainForm : XtraForm
{
    public MainForm(ScopedOperationRunner operations, CurrentUserSession session)
    {
        Operations = operations ?? throw new ArgumentNullException(nameof(operations));
        ArgumentNullException.ThrowIfNull(session);
        var user = session.RequireUser();

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = $"TaskFlow — {user.DisplayName}";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(800, 600);
        ClientSize = new Size(1200, 800);
    }

    /// <summary>Servis çağrıları için: <c>await Operations.RunAsync&lt;IProjectService, ...&gt;(...)</c>.</summary>
    internal ScopedOperationRunner Operations { get; }
}
