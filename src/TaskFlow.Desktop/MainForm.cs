using DevExpress.XtraEditors;
using TaskFlow.Infrastructure.DependencyInjection;

namespace TaskFlow.Desktop;

/// <summary>
/// Geçici ana form (DevExpress XtraForm; tema <see cref="DesktopTheme"/> ile uygulanır). Kalıcı DbContext veya servis tutmaz; her kullanıcı işlemi
/// <see cref="ScopedOperationRunner"/> ile kendi DI scope'unda çalıştırılacaktır.
/// </summary>
public sealed class MainForm : XtraForm
{
    public MainForm(ScopedOperationRunner operations)
    {
        Operations = operations ?? throw new ArgumentNullException(nameof(operations));

        Text = "TaskFlow";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(800, 600);
        ClientSize = new Size(1200, 800);
    }

    /// <summary>Servis çağrıları için: <c>await Operations.RunAsync&lt;IProjectService, ...&gt;(...)</c>.</summary>
    internal ScopedOperationRunner Operations { get; }
}
