namespace TaskFlow.Desktop.Ui;

/// <summary>
/// WXI Clearness teması üzerinde kullanılan vurgu renkleri ve yazı tipleri. Yazı boyutları punto cinsindendir,
/// bu nedenle DPI ile birlikte ölçeklenir.
/// </summary>
internal static class UiPalette
{
    public static readonly Color Navy = Color.FromArgb(0x1B, 0x2A, 0x4A);
    public static readonly Color Blue = Color.FromArgb(0x25, 0x63, 0xEB);
    public static readonly Color BlueHover = Color.FromArgb(0x1D, 0x4E, 0xD8);
    public static readonly Color BluePressed = Color.FromArgb(0x1E, 0x40, 0xAF);
    public static readonly Color Muted = Color.FromArgb(0x5B, 0x64, 0x75);
    public static readonly Color Error = Color.FromArgb(0xB4, 0x23, 0x18);
    public static readonly Color Success = Color.FromArgb(0x06, 0x76, 0x47);
    public static readonly Color Warning = Color.FromArgb(0xB5, 0x47, 0x08);

    // Ana uygulama yüzeyleri
    public static readonly Color NavyLight = Color.FromArgb(0x2B, 0x3D, 0x66);
    public static readonly Color NavyText = Color.FromArgb(0xC9, 0xD3, 0xE6);
    public static readonly Color NavyDisabledText = Color.FromArgb(0x7A, 0x87, 0xA3);
    public static readonly Color Surface = Color.FromArgb(0xF4, 0xF6, 0xFA);
    public static readonly Color Card = Color.White;
    public static readonly Color Border = Color.FromArgb(0xE2, 0xE7, 0xEF);
    public static readonly Color ErrorBackground = Color.FromArgb(0xFD, 0xEC, 0xEA);
    public static readonly Color InfoBackground = Color.FromArgb(0xEA, 0xF1, 0xFE);
    public static readonly Color SuccessBackground = Color.FromArgb(0xE6, 0xF4, 0xEC);
    public static readonly Color WarningBackground = Color.FromArgb(0xFD, 0xF0, 0xE1);
    public static readonly Color NeutralBackground = Color.FromArgb(0xEC, 0xEF, 0xF4);

    public const string FontFamily = "Segoe UI";

    public static readonly Font Title = new(FontFamily, 24f, FontStyle.Bold);
    public static readonly Font Subtitle = new(FontFamily, 10.5f);
    public static readonly Font Label = new(FontFamily, 10f, FontStyle.Bold);
    public static readonly Font Body = new(FontFamily, 10.5f);
    public static readonly Font Small = new(FontFamily, 9.5f);
    public static readonly Font Button = new(FontFamily, 11f, FontStyle.Bold);
    public static readonly Font PageTitle = new(FontFamily, 16f, FontStyle.Bold);
    public static readonly Font SectionTitle = new(FontFamily, 12f, FontStyle.Bold);
    public static readonly Font StatValue = new(FontFamily, 22f, FontStyle.Bold);
    public static readonly Font Brand = new(FontFamily, 17f, FontStyle.Bold);
    public static readonly Font Navigation = new(FontFamily, 10.5f);
    public static readonly Font Badge = new(FontFamily, 9f, FontStyle.Bold);
    public static readonly Font Link = new(FontFamily, 10f, FontStyle.Bold | FontStyle.Underline);
}
