using DevExpress.Utils;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;

namespace TaskFlow.Desktop.Ui;

/// <summary>
/// Formlarda tekrar eden DevExpress kontrollerini tutarlı görünümle oluşturur. Ölçüler 96 DPI'ya göre verilir;
/// formlar <see cref="AutoScaleMode.Dpi"/> ile bunları ekran DPI'ına ölçekler.
/// </summary>
internal static class UiFactory
{
    /// <summary>Form içerik sütununun mantıksal genişliği (96 DPI).</summary>
    public const int ContentWidth = 380;

    public const int AccentBarHeight = 5;

    public static TableLayoutPanel CreateContentTable()
    {
        var table = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Location = new Point(0, AccentBarHeight),
            Padding = new Padding(44, 36, 44, 32),
            BackColor = Color.Transparent
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        return table;
    }

    public static void AddRow(TableLayoutPanel table, Control control)
    {
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(control, 0, table.RowCount++);
    }

    /// <summary>
    /// Formu 96 DPI ölçüleriyle hazırlar; içerik eklendikten sonra <see cref="Form.ResumeLayout(bool)"/> ile
    /// ekran DPI'ına ölçeklenir. Form, içerik tablosunun boyutuna göre kendini boyutlandırır.
    /// </summary>
    public static void ConfigureDialog(Form form, string title)
    {
        form.AutoScaleDimensions = new SizeF(96F, 96F);
        form.AutoScaleMode = AutoScaleMode.Dpi;
        form.Text = title;
        form.FormBorderStyle = FormBorderStyle.FixedSingle;
        form.MaximizeBox = false;
        form.StartPosition = FormStartPosition.CenterScreen;
        form.AutoSize = true;
        form.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        form.Font = UiPalette.Body;
    }

    public static Panel CreateAccentBar() => new()
    {
        Dock = DockStyle.Top,
        Height = AccentBarHeight,
        BackColor = UiPalette.Blue
    };

    public static LabelControl CreateText(string text, Font font, Color color, Padding margin) => Wrap(new LabelControl
    {
        Text = text,
        Margin = margin,
        Appearance = { Font = font, ForeColor = color, Options = { UseFont = true, UseForeColor = true } }
    });

    public static LabelControl CreateTitle(string text) =>
        CreateText(text, UiPalette.Title, UiPalette.Navy, new Padding(0, 0, 0, 2));

    public static LabelControl CreateSubtitle(string text) =>
        CreateText(text, UiPalette.Subtitle, UiPalette.Muted, new Padding(0, 0, 0, 22));

    /// <summary>Alan etiketi; metindeki &amp; ile Alt kısayolu tanımlanır ve odak sıradaki alana geçer.</summary>
    public static LabelControl CreateFieldLabel(string text)
    {
        var label = CreateText(text, UiPalette.Label, UiPalette.Navy, new Padding(0, 10, 0, 4));
        label.UseMnemonic = true;
        return label;
    }

    public static TextEdit CreateTextEdit(string accessibleName, string? prompt = null, bool isPassword = false)
    {
        var edit = new TextEdit
        {
            Width = ContentWidth,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 0, 0, 2),
            AccessibleName = accessibleName
        };
        edit.Properties.Appearance.Font = UiPalette.Body;
        edit.Properties.Appearance.Options.UseFont = true;
        edit.Properties.UseSystemPasswordChar = isPassword;
        if (prompt is not null)
        {
            edit.Properties.NullValuePrompt = prompt;
        }

        return edit;
    }

    public static CheckEdit CreateCheck(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 6, 0, 0),
        Properties = { Appearance = { Font = UiPalette.Small, ForeColor = UiPalette.Muted, Options = { UseFont = true, UseForeColor = true } } }
    };

    /// <summary>Hata/bilgi mesajı alanı; boşken gizlidir.</summary>
    public static LabelControl CreateMessageLabel()
    {
        var label = CreateText(string.Empty, UiPalette.Small, UiPalette.Error, new Padding(0, 12, 0, 0));
        label.Visible = false;
        return label;
    }

    public static void ShowMessage(LabelControl label, string? message, bool isError = true)
    {
        label.Text = message ?? string.Empty;
        label.Appearance.ForeColor = isError ? UiPalette.Error : UiPalette.Success;
        label.Visible = !string.IsNullOrEmpty(message);
    }

    public static SimpleButton CreatePrimaryButton(string text)
    {
        var button = new SimpleButton
        {
            Text = text,
            Dock = DockStyle.Fill,
            Height = 42,
            Margin = new Padding(0, 18, 0, 0),
            Cursor = Cursors.Hand
        };
        button.Appearance.Font = UiPalette.Button;
        button.Appearance.BackColor = UiPalette.Blue;
        button.Appearance.ForeColor = Color.White;
        button.Appearance.Options.UseFont = true;
        button.Appearance.Options.UseBackColor = true;
        button.Appearance.Options.UseForeColor = true;
        button.AppearanceHovered.BackColor = UiPalette.BlueHover;
        button.AppearanceHovered.ForeColor = Color.White;
        button.AppearanceHovered.Options.UseBackColor = true;
        button.AppearanceHovered.Options.UseForeColor = true;
        button.AppearancePressed.BackColor = UiPalette.BluePressed;
        button.AppearancePressed.ForeColor = Color.White;
        button.AppearancePressed.Options.UseBackColor = true;
        button.AppearancePressed.Options.UseForeColor = true;
        return button;
    }

    /// <summary>Bağlantı görünümlü, klavyeyle odaklanabilen düğme.</summary>
    public static SimpleButton CreateLinkButton(string text)
    {
        var button = new SimpleButton
        {
            Text = text,
            PaintStyle = PaintStyles.Light,
            AutoSize = true,
            Cursor = Cursors.Hand,
            Margin = new Padding(0)
        };
        button.Appearance.Font = UiPalette.Link;
        button.Appearance.ForeColor = UiPalette.Blue;
        button.Appearance.Options.UseFont = true;
        button.Appearance.Options.UseForeColor = true;
        return button;
    }

    private static LabelControl Wrap(LabelControl label)
    {
        label.AutoSizeMode = LabelAutoSizeMode.Vertical;
        label.Dock = DockStyle.Fill;
        label.Appearance.TextOptions.WordWrap = WordWrap.Wrap;
        return label;
    }
}
