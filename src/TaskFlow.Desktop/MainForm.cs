using DevExpress.XtraBars.Navigation;
using DevExpress.XtraEditors;
using TaskFlow.Desktop.Session;
using TaskFlow.Desktop.Ui;
using TaskFlow.Desktop.Views;
using TaskFlow.Infrastructure.DependencyInjection;

namespace TaskFlow.Desktop;

/// <summary>
/// Ana uygulama penceresi: solda lacivert gezinme menüsü (AccordionControl), üstte sayfa başlığı ve kullanıcı
/// bilgisi, ortada ekranların (UserControl) yerleştirildiği içerik alanı. Oturum açılmadan oluşturulamaz.
/// Ekran değişiminde önceki ekran dispose edilir; böylece bekleyen işlemleri iptal edilir.
/// </summary>
public sealed class MainForm : XtraForm
{
    private readonly ScopedOperationRunner _operations;
    private readonly CurrentUserSession _session;
    private readonly Panel _contentHost;
    private readonly LabelControl _pageTitle;
    private readonly AccordionControl _navigation;
    private readonly NotificationCenter _notifications;
    private readonly NavigationEntry _notificationsEntry;
    private NavigationEntry? _currentEntry;
    private Control? _currentView;

    public MainForm(ScopedOperationRunner operations, CurrentUserSession session)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        var user = session.RequireUser();

        // Oturum ömrüne bağlı hatırlatma zamanlayıcısı ve okunmamış sayacı; form kapanınca durdurulur.
        _notifications = new NotificationCenter(_operations, _session);

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "TaskFlow";
        Font = UiPalette.Body;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1024, 680);
        ClientSize = new Size(1280, 800);

        _contentHost = new Panel { Dock = DockStyle.Fill, BackColor = UiPalette.Surface };
        _pageTitle = UiFactory.CreateText(string.Empty, UiPalette.PageTitle, UiPalette.Navy, new Padding(0));
        _pageTitle.Dock = DockStyle.None;
        _pageTitle.AutoSizeMode = LabelAutoSizeMode.Default;
        _pageTitle.Anchor = AnchorStyles.Left;

        NavigationEntry[] entries =
        [
            new("Genel Bakış", () => new DashboardView(_operations, _session)),
            new("Projeler", () => new ProjectsView(_operations, _session)),
            new("Kanban Panosu", () => new KanbanView(_operations, _session, _notifications)),
            new("Görevler", () => new WorkItemsView(_operations, _session)),
            new("Takvim", () => new CalendarView(_operations, _session)),
            new("Bildirimler", () => new NotificationsView(_operations, _session, _notifications)),
            new("AI Asistanı", () => new AiAssistantView(_operations, _session))
        ];
        _notificationsEntry = entries.Single(entry => entry.Text == "Bildirimler");
        _navigation = CreateNavigation(entries);
        _notifications.UnreadCountChanged += OnUnreadCountChanged;

        // Dock sırası: son eklenen önce yerleşir. Menü tam yükseklikte solda, başlık içeriğin üstünde.
        Controls.Add(_contentHost);
        Controls.Add(CreateHeader(user.DisplayName));
        Controls.Add(CreateSidebar(_navigation));

        ResumeLayout(false);
        PerformLayout();

        Navigate(entries[0]);
    }

    /// <summary>Kullanıcı "Çıkış Yap" ile kapattıysa true; uygulama giriş ekranına döner.</summary>
    public bool SignOutRequested { get; private set; }

    private sealed record NavigationEntry(string Text, Func<Control>? CreateView)
    {
        public bool IsAvailable => CreateView is not null;
    }

    private AccordionControl CreateNavigation(IEnumerable<NavigationEntry> entries)
    {
        var accordion = new AccordionControl
        {
            Dock = DockStyle.Fill,
            AllowItemSelection = true,
            ShowFilterControl = ShowFilterControl.Never,
            ScrollBarMode = ScrollBarMode.Auto
        };

        var appearance = accordion.Appearance;
        appearance.AccordionControl.BackColor = UiPalette.Navy;
        appearance.AccordionControl.Options.UseBackColor = true;
        SetItemAppearance(appearance.Item.Normal, Color.Empty, UiPalette.NavyText);
        SetItemAppearance(appearance.Item.Hovered, UiPalette.NavyLight, Color.White);
        SetItemAppearance(appearance.Item.Pressed, UiPalette.Blue, Color.White);
        SetItemAppearance(appearance.Item.Disabled, Color.Empty, UiPalette.NavyDisabledText);

        foreach (var entry in entries)
        {
            var element = new AccordionControlElement(ElementStyle.Item)
            {
                Text = entry.Text,
                Tag = entry,
                Enabled = entry.IsAvailable,
                Height = 44
            };
            accordion.Elements.Add(element);
        }

        accordion.ElementClick += (_, e) =>
        {
            if (e.Element.Tag is NavigationEntry { IsAvailable: true } entry)
            {
                Navigate(entry);
            }
        };

        return accordion;
    }

    private static void SetItemAppearance(DevExpress.Utils.AppearanceObject appearance, Color backColor, Color foreColor)
    {
        appearance.Font = UiPalette.Navigation;
        appearance.ForeColor = foreColor;
        appearance.Options.UseFont = true;
        appearance.Options.UseForeColor = true;
        if (!backColor.IsEmpty)
        {
            appearance.BackColor = backColor;
            appearance.Options.UseBackColor = true;
        }
    }

    private static Panel CreateSidebar(AccordionControl navigation)
    {
        var sidebar = new Panel { Dock = DockStyle.Left, Width = 232, BackColor = UiPalette.Navy };
        var brand = new LabelControl
        {
            Text = "TaskFlow",
            Dock = DockStyle.Top,
            AutoSizeMode = LabelAutoSizeMode.None,
            Height = 68,
            Padding = new Padding(22, 0, 0, 0),
            Appearance =
            {
                Font = UiPalette.Brand,
                ForeColor = Color.White,
                TextOptions = { VAlignment = DevExpress.Utils.VertAlignment.Center },
                Options = { UseFont = true, UseForeColor = true, UseTextOptions = true }
            }
        };

        sidebar.Controls.Add(navigation);
        sidebar.Controls.Add(brand);
        return sidebar;
    }

    private Control CreateHeader(string displayName)
    {
        var header = new CardPanel
        {
            Dock = DockStyle.Top,
            Height = 68,
            Margin = new Padding(0),
            Padding = new Padding(24, 0, 20, 0)
        };

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Color.Transparent };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var userName = new LabelControl
        {
            Text = displayName,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 0, 16, 0),
            AccessibleName = "Aktif kullanıcı",
            Appearance = { Font = UiPalette.Label, ForeColor = UiPalette.Navy, Options = { UseFont = true, UseForeColor = true } }
        };

        var signOut = new SimpleButton { Text = "Çıkış &Yap", AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(0) };
        signOut.Click += (_, _) => SignOut();

        layout.Controls.Add(_pageTitle, 0, 0);
        layout.Controls.Add(userName, 1, 0);
        layout.Controls.Add(signOut, 2, 0);
        header.Controls.Add(layout);
        return header;
    }

    private void Navigate(NavigationEntry entry)
    {
        if (ReferenceEquals(entry, _currentEntry) || entry.CreateView is null)
        {
            return;
        }

        var previous = _currentView;
        var view = entry.CreateView();
        view.Dock = DockStyle.Fill;

        _contentHost.SuspendLayout();
        _contentHost.Controls.Add(view);
        _contentHost.ResumeLayout(true);

        _currentEntry = entry;
        _currentView = view;
        _pageTitle.Text = entry.Text;
        _navigation.SelectedElement = _navigation.Elements.FirstOrDefault(e => ReferenceEquals(e.Tag, entry));

        // Önceki ekranı kaldırmak, bekleyen işlemlerini iptal eder.
        previous?.Dispose();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);

        // İlk hatırlatma kontrolü giriş sonrası hemen, sonra 60 saniyede bir arka planda yapılır.
        _notifications.Start();
    }

    /// <summary>Menüde okunmamış bildirim sayısını gösterir (ör. "Bildirimler (3)"; 99'dan fazlası "99+").</summary>
    private void OnUnreadCountChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || _navigation.Elements.FirstOrDefault(element => ReferenceEquals(element.Tag, _notificationsEntry)) is not { } element)
        {
            return;
        }

        var count = _notifications.UnreadCount ?? 0;
        element.Text = count switch
        {
            <= 0 => _notificationsEntry.Text,
            > 99 => $"{_notificationsEntry.Text} (99+)",
            _ => $"{_notificationsEntry.Text} ({count})"
        };
        element.Hint = count > 0 ? $"{count} okunmamış bildirim" : "Okunmamış bildirim yok";
    }

    /// <summary>
    /// Çıkış yapıldığında veya uygulama kapanırken zamanlayıcı durdurulur ve bekleyen işlemler iptal edilir;
    /// dönen eski oturum sonuçları yeni oturumu etkilemez.
    /// </summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel)
        {
            _notifications.UnreadCountChanged -= OnUnreadCountChanged;
            _notifications.Dispose();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _notifications.Dispose();
        }

        base.Dispose(disposing);
    }

    private void SignOut()
    {
        SignOutRequested = true;
        Close();
    }
}
