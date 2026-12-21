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

    public const string FontFamily = "Segoe UI";

    public static readonly Font Title = new(FontFamily, 24f, FontStyle.Bold);
    public static readonly Font Subtitle = new(FontFamily, 10.5f);
    public static readonly Font Label = new(FontFamily, 10f, FontStyle.Bold);
    public static readonly Font Body = new(FontFamily, 10.5f);
    public static readonly Font Small = new(FontFamily, 9.5f);
    public static readonly Font Button = new(FontFamily, 11f, FontStyle.Bold);
    public static readonly Font Link = new(FontFamily, 10f, FontStyle.Bold | FontStyle.Underline);
}
