using DevExpress.XtraEditors;

namespace TaskFlow.Desktop.Ui;

/// <summary>Proje adı, "tamamlanan/toplam · oran" bilgisi ve ilerleme çubuğundan oluşan satır.</summary>
internal sealed class ProjectProgressRow : TableLayoutPanel
{
    public ProjectProgressRow(string projectName, int doneCount, int totalCount, double completionRate)
    {
        ColumnCount = 2;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Dock = DockStyle.Top;
        Margin = new Padding(0, 0, 0, 14);
        BackColor = Color.Transparent;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var name = new LabelControl
        {
            Text = projectName,
            AutoSizeMode = LabelAutoSizeMode.None,
            Dock = DockStyle.Fill,
            Height = 22,
            Margin = new Padding(0, 0, 8, 2),
            AutoEllipsis = true,
            Appearance = { Font = UiPalette.Body, ForeColor = UiPalette.Navy, Options = { UseFont = true, UseForeColor = true } }
        };

        var detailText = totalCount == 0
            ? "Görev yok"
            : $"{doneCount}/{totalCount} görev · {UiFormats.Percent(completionRate)}";
        var detail = new LabelControl
        {
            Text = detailText,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 0, 0, 2),
            Appearance = { Font = UiPalette.Small, ForeColor = UiPalette.Muted, Options = { UseFont = true, UseForeColor = true } }
        };

        var bar = new ProgressBarControl
        {
            Dock = DockStyle.Fill,
            Height = 10,
            Margin = new Padding(0),
            AccessibleName = $"{projectName} ilerlemesi",
            Properties = { Minimum = 0, Maximum = 100, ShowTitle = false }
        };
        bar.Position = (int)Math.Round(Math.Clamp(completionRate, 0, 100));

        Controls.Add(name, 0, 0);
        Controls.Add(detail, 1, 0);
        Controls.Add(bar, 0, 1);
        SetColumnSpan(bar, 2);
    }
}
