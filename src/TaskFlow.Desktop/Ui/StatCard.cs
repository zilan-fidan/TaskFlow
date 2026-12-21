using DevExpress.XtraEditors;

namespace TaskFlow.Desktop.Ui;

/// <summary>Başlık ve büyük sayı gösteren istatistik kartı.</summary>
internal sealed class StatCard : CardPanel
{
    private const string Placeholder = "—";
    private readonly LabelControl _value;

    public StatCard(string caption, Color accentColor)
    {
        AccentColor = accentColor;
        Dock = DockStyle.Fill;
        Height = 92;

        var captionLabel = UiFactory.CreateText(caption, UiPalette.Small, UiPalette.Muted, new Padding(0));
        captionLabel.Dock = DockStyle.Top;

        _value = UiFactory.CreateText(Placeholder, UiPalette.StatValue, UiPalette.Navy, new Padding(0));
        _value.Dock = DockStyle.Top;
        _value.AccessibleName = caption;

        Controls.Add(_value);
        Controls.Add(captionLabel);
    }

    public void SetValue(int value) => _value.Text = value.ToString("N0", UiFormats.Culture);

    public void Clear() => _value.Text = Placeholder;
}
