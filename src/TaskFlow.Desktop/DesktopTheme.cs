using DevExpress.LookAndFeel;
using DevExpress.Skins;

namespace TaskFlow.Desktop;

/// <summary>
/// DevExpress tema altyapısı. Form oluşturulmadan önce bir kez çağrılmalıdır.
/// Sade, modern ve açık renkli görünüm için WXI skin'i "Clearness" paletiyle kullanılır.
/// DPI ayarı ApplicationConfiguration.Initialize (PerMonitorV2) ile yapıldığı için burada tekrarlanmaz.
/// </summary>
internal static class DesktopTheme
{
    public static void Apply()
    {
        SkinManager.EnableFormSkins();
        UserLookAndFeel.Default.SetSkinStyle(SkinSvgPalette.WXI.Clearness);
    }
}
