using System.ComponentModel;

namespace TaskFlow.Desktop.Ui;

/// <summary>Beyaz zeminli, ince kenarlıklı kart; isteğe bağlı olarak solda renkli vurgu şeridi çizer.</summary>
internal class CardPanel : Panel
{
    public CardPanel()
    {
        BackColor = UiPalette.Card;
        Padding = new Padding(18, 14, 18, 14);
        Margin = new Padding(0, 0, 12, 12);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    /// <summary>Boşsa şerit çizilmez. Yalnızca koddan ayarlanır; Designer serileştirmez.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color AccentColor { get; set; } = Color.Empty;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var border = new Pen(UiPalette.Border);
        e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);

        if (!AccentColor.IsEmpty)
        {
            using var accent = new SolidBrush(AccentColor);
            e.Graphics.FillRectangle(accent, 0, 0, LogicalToDeviceUnits(4), Height);
        }
    }
}
