using DevExpress.Utils;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Views.Grid;
using DevExpress.XtraSplashScreen;
using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Dashboard;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Desktop.Session;
using TaskFlow.Desktop.Ui;
using TaskFlow.Infrastructure.DependencyInjection;

namespace TaskFlow.Desktop.Views;

/// <summary>
/// Genel bakış ekranı. Veriler yalnızca oturumdaki kullanıcı için IDashboardService'ten gelir (sahiplik
/// kontrolü serviste yapılır). Her yükleme ayrı bir DI scope'unda ve arka planda çalışır; ekran kapanınca
/// bekleyen yükleme iptal edilir.
/// </summary>
public sealed class DashboardView : XtraUserControl
{
    private const string LoadErrorMessage = "Genel bakış yüklenemedi. Yenile düğmesiyle tekrar deneyebilirsiniz.";
    private const string NoProjectsMessage = "Henüz bir projeniz yok. Proje oluşturduğunuzda istatistikler burada görünecek.";
    private const string NoUpcomingMessage = "Önümüzdeki 7 gün içinde teslim edilecek görev yok.";

    private readonly ScopedOperationRunner _operations;
    private readonly CurrentUserSession _session;
    private readonly CancellationTokenSource _lifetime = new();

    private readonly SimpleButton _refreshButton;
    private readonly LabelControl _lastUpdated;
    private readonly Panel _banner;
    private readonly LabelControl _bannerText;
    private readonly StatCard _totalProjects;
    private readonly StatCard _totalWorkItems;
    private readonly StatCard _overdue;
    private readonly StatCard _dueSoon;
    private readonly StatCard _todo;
    private readonly StatCard _inProgress;
    private readonly StatCard _done;
    private readonly StatCard _unread;
    private readonly LabelControl _overallRate;
    private readonly ProgressBarControl _overallBar;
    private readonly TableLayoutPanel _projectList;
    private readonly GridControl _grid;
    private readonly GridView _gridView;

    private bool _isLoading;
    private bool _hasData;
    private IOverlaySplashScreenHandle? _overlay;

    public DashboardView(ScopedOperationRunner operations, CurrentUserSession session)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _session = session ?? throw new ArgumentNullException(nameof(session));

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Appearance.BackColor = UiPalette.Surface;
        Appearance.Options.UseBackColor = true;

        _refreshButton = new SimpleButton { Text = "&Yenile", AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(0) };
        _refreshButton.Click += async (_, _) => await RefreshAsync();
        _lastUpdated = UiFactory.CreateText(string.Empty, UiPalette.Small, UiPalette.Muted, new Padding(0));
        _lastUpdated.Dock = DockStyle.None;
        _lastUpdated.AutoSizeMode = LabelAutoSizeMode.Default;
        _lastUpdated.Anchor = AnchorStyles.Left;

        _bannerText = UiFactory.CreateText(string.Empty, UiPalette.Body, UiPalette.Navy, new Padding(0));
        _banner = new Panel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(14, 10, 14, 10),
            Margin = new Padding(0, 0, 12, 12),
            Visible = false
        };
        _banner.Controls.Add(_bannerText);

        _totalProjects = new StatCard("Toplam proje", UiPalette.Navy);
        _totalWorkItems = new StatCard("Toplam görev", UiPalette.Blue);
        _overdue = new StatCard("Geciken", UiPalette.Error);
        _dueSoon = new StatCard("Teslimi yaklaşan (24 saat)", UiPalette.Warning);
        _todo = new StatCard("Yapılacak", UiPalette.Muted);
        _inProgress = new StatCard("Devam eden", UiPalette.Blue);
        _done = new StatCard("Tamamlanan", UiPalette.Success);
        _unread = new StatCard("Okunmamış bildirim", UiPalette.NavyLight);

        _overallRate = UiFactory.CreateText("—", UiPalette.SectionTitle, UiPalette.Navy, new Padding(0));
        _overallRate.Dock = DockStyle.None;
        _overallRate.AutoSizeMode = LabelAutoSizeMode.Default;
        _overallRate.Anchor = AnchorStyles.Right;
        _overallBar = new ProgressBarControl
        {
            Dock = DockStyle.Fill,
            Height = 14,
            Margin = new Padding(0, 6, 0, 0),
            AccessibleName = "Genel tamamlanma oranı",
            Properties = { Minimum = 0, Maximum = 100, ShowTitle = false }
        };

        _projectList = new TableLayoutPanel
        {
            ColumnCount = 1,
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.Transparent
        };
        _projectList.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        (_grid, _gridView) = CreateUpcomingGrid();

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            Padding = new Padding(24, 20, 12, 12),
            BackColor = UiPalette.Surface
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(CreateToolbar(), 0, 0);
        root.Controls.Add(_banner, 0, 1);
        root.Controls.Add(CreateStatGrid(), 0, 2);
        root.Controls.Add(CreateBottomArea(), 0, 3);

        Controls.Add(root);
        ResumeLayout(false);
        PerformLayout();
    }

    private bool IsAlive => !IsDisposed && !Disposing && !_lifetime.IsCancellationRequested;

    /// <summary>Özeti yeniden yükler. Yükleme sürerken yapılan çağrılar yok sayılır.</summary>
    public async Task RefreshAsync()
    {
        if (_isLoading || !IsAlive)
        {
            return;
        }

        SetLoading(true);
        try
        {
            var ownerId = _session.RequireUser().Id;
            var result = await _operations.RunInBackgroundAsync<IDashboardService, ServiceResult<DashboardSummaryDto>>(
                (dashboard, token) => dashboard.GetSummaryAsync(ownerId, token),
                _lifetime.Token);

            if (!IsAlive)
            {
                return;
            }

            if (result.IsSuccess && result.Value is not null)
            {
                Bind(result.Value);
            }
            else
            {
                ShowBanner(result.ErrorMessage ?? LoadErrorMessage, isError: true);
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // Ekran kapatıldı.
        }
        catch (Exception)
        {
            // Ham istisna gösterilmez; önceki veriler (varsa) ekranda kalır.
            if (IsAlive)
            {
                ShowBanner(LoadErrorMessage, isError: true);
            }
        }
        finally
        {
            if (IsAlive)
            {
                SetLoading(false);
            }
            else
            {
                _isLoading = false;
            }
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            _ = RefreshAsync();
        }
    }

    private void SetLoading(bool isLoading)
    {
        _isLoading = isLoading;
        _refreshButton.Enabled = !isLoading;
        _refreshButton.Text = isLoading ? "Yükleniyor…" : "&Yenile";

        if (isLoading && _overlay is null && IsHandleCreated)
        {
            _overlay = SplashScreenManager.ShowOverlayForm(this);
        }
        else if (!isLoading)
        {
            CloseOverlay();
        }
    }

    private void CloseOverlay()
    {
        if (_overlay is not null)
        {
            SplashScreenManager.CloseOverlayForm(_overlay);
            _overlay = null;
        }
    }

    private void Bind(DashboardSummaryDto summary)
    {
        _totalProjects.SetValue(summary.TotalProjects);
        _totalWorkItems.SetValue(summary.TotalWorkItems);
        _overdue.SetValue(summary.OverdueCount);
        _dueSoon.SetValue(summary.DueSoonCount);
        _todo.SetValue(summary.TodoCount);
        _inProgress.SetValue(summary.InProgressCount);
        _done.SetValue(summary.DoneCount);
        _unread.SetValue(summary.UnreadNotificationCount);

        _overallRate.Text = UiFormats.Percent(summary.CompletionRate);
        _overallBar.Position = (int)Math.Round(Math.Clamp(summary.CompletionRate, 0, 100));

        BindProjects(summary.ProjectProgress);

        _hasData = true;
        _grid.DataSource = summary.UpcomingWorkItems
            .Select(item => new UpcomingWorkItemRow
            {
                Title = item.Title,
                ProjectName = item.ProjectName,
                Status = item.Status.ToTurkish(),
                Priority = DisplayNames.Priority(item.Priority),
                DueAt = UiFormats.LocalDateTime(item.DueAtUtc)
            })
            .ToList();

        _lastUpdated.Text = $"Son güncelleme: {DateTime.Now.ToString("HH:mm", UiFormats.Culture)}";

        if (summary.TotalProjects == 0)
        {
            ShowBanner(NoProjectsMessage, isError: false);
        }
        else
        {
            _banner.Visible = false;
        }
    }

    private void BindProjects(IReadOnlyList<ProjectProgressDto> projects)
    {
        _projectList.SuspendLayout();
        var oldRows = _projectList.Controls.Cast<Control>().ToList();
        _projectList.Controls.Clear();
        _projectList.RowStyles.Clear();
        _projectList.RowCount = 0;
        foreach (var row in oldRows)
        {
            row.Dispose();
        }

        if (projects.Count == 0)
        {
            var empty = UiFactory.CreateText("Henüz proje yok.", UiPalette.Body, UiPalette.Muted, new Padding(0, 4, 0, 0));
            empty.Dock = DockStyle.Top;
            UiFactory.AddRow(_projectList, empty);
        }

        foreach (var project in projects)
        {
            UiFactory.AddRow(_projectList, new ProjectProgressRow(
                project.ProjectName, project.DoneCount, project.TotalWorkItems, project.CompletionRate));
        }

        _projectList.ResumeLayout(true);
    }

    private void ShowBanner(string message, bool isError)
    {
        _bannerText.Text = message;
        _bannerText.Appearance.ForeColor = isError ? UiPalette.Error : UiPalette.Navy;
        _banner.BackColor = isError ? UiPalette.ErrorBackground : UiPalette.InfoBackground;
        _banner.Visible = true;
    }

    private TableLayoutPanel CreateToolbar()
    {
        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            Margin = new Padding(0, 0, 12, 12),
            BackColor = Color.Transparent
        };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        toolbar.Controls.Add(_lastUpdated, 0, 0);
        toolbar.Controls.Add(_refreshButton, 1, 0);
        return toolbar;
    }

    private TableLayoutPanel CreateStatGrid()
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 4,
            Margin = new Padding(0),
            BackColor = Color.Transparent
        };
        for (var i = 0; i < 4; i++)
        {
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        }

        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        StatCard[] cards = [_totalProjects, _totalWorkItems, _overdue, _dueSoon, _todo, _inProgress, _done, _unread];
        for (var i = 0; i < cards.Length; i++)
        {
            grid.Controls.Add(cards[i], i % 4, i / 4);
        }

        return grid;
    }

    private TableLayoutPanel CreateBottomArea()
    {
        var area = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Margin = new Padding(0),
            BackColor = Color.Transparent
        };
        area.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        area.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        area.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        area.Controls.Add(CreateProjectCard(), 0, 0);
        area.Controls.Add(CreateUpcomingCard(), 1, 0);
        return area;
    }

    private CardPanel CreateProjectCard()
    {
        var card = new CardPanel { Dock = DockStyle.Fill };

        var overall = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            Margin = new Padding(0),
            Padding = new Padding(0, 8, 0, 16),
            BackColor = Color.Transparent
        };
        overall.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        overall.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        overall.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        overall.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var overallCaption = UiFactory.CreateText("Genel tamamlanma", UiPalette.Body, UiPalette.Muted, new Padding(0));
        overallCaption.Dock = DockStyle.None;
        overallCaption.AutoSizeMode = LabelAutoSizeMode.Default;
        overallCaption.Anchor = AnchorStyles.Left;
        overall.Controls.Add(overallCaption, 0, 0);
        overall.Controls.Add(_overallRate, 1, 0);
        overall.Controls.Add(_overallBar, 0, 1);
        overall.SetColumnSpan(_overallBar, 2);

        var scroller = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.Transparent };
        scroller.Controls.Add(_projectList);

        // Dock sırası: son eklenen önce yerleşir (başlık en üstte, liste kalan alanı doldurur).
        card.Controls.Add(scroller);
        card.Controls.Add(overall);
        card.Controls.Add(CreateSectionTitle("Proje ilerlemesi"));
        return card;
    }

    private CardPanel CreateUpcomingCard()
    {
        var card = new CardPanel { Dock = DockStyle.Fill };
        card.Controls.Add(_grid);
        card.Controls.Add(CreateSectionTitle("Yaklaşan görevler (7 gün)"));
        return card;
    }

    private static LabelControl CreateSectionTitle(string text)
    {
        var title = UiFactory.CreateText(text, UiPalette.SectionTitle, UiPalette.Navy, new Padding(0));
        title.Dock = DockStyle.Top;
        title.Padding = new Padding(0, 0, 0, 8);
        return title;
    }

    private (GridControl Grid, GridView View) CreateUpcomingGrid()
    {
        var grid = new GridControl { Dock = DockStyle.Fill };
        var view = new GridView(grid);
        grid.MainView = view;
        grid.ViewCollection.Add(view);

        view.OptionsBehavior.Editable = false;
        view.OptionsBehavior.ReadOnly = true;
        view.OptionsView.ShowGroupPanel = false;
        view.OptionsView.ShowIndicator = false;
        view.OptionsView.ColumnAutoWidth = true;
        view.OptionsView.ShowVerticalLines = DefaultBoolean.False;
        view.OptionsCustomization.AllowGroup = false;
        view.OptionsCustomization.AllowSort = false;
        view.OptionsCustomization.AllowFilter = false;
        view.OptionsMenu.EnableColumnMenu = false;
        view.OptionsSelection.EnableAppearanceFocusedCell = false;
        view.FocusRectStyle = DrawFocusRectStyle.RowFocus;
        view.Appearance.Row.Font = UiPalette.Body;
        view.Appearance.Row.Options.UseFont = true;
        view.Appearance.HeaderPanel.Font = UiPalette.Label;
        view.Appearance.HeaderPanel.Options.UseFont = true;
        view.RowHeight = 30;

        AddColumn(view, nameof(UpcomingWorkItemRow.Title), "Görev", 220);
        AddColumn(view, nameof(UpcomingWorkItemRow.ProjectName), "Proje", 140);
        AddColumn(view, nameof(UpcomingWorkItemRow.Status), "Durum", 100);
        AddColumn(view, nameof(UpcomingWorkItemRow.Priority), "Öncelik", 80);
        AddColumn(view, nameof(UpcomingWorkItemRow.DueAt), "Teslim", 120);

        view.CustomDrawEmptyForeground += (_, e) =>
        {
            if (!_hasData || view.RowCount > 0)
            {
                return;
            }

            e.Appearance.Font = UiPalette.Body;
            e.Appearance.ForeColor = UiPalette.Muted;
            e.Appearance.TextOptions.HAlignment = HorzAlignment.Center;
            e.Appearance.TextOptions.VAlignment = VertAlignment.Center;
            e.Appearance.DrawString(e.Cache, NoUpcomingMessage, e.Bounds);
            e.Handled = true;
        };

        return (grid, view);
    }

    private static void AddColumn(GridView view, string fieldName, string caption, int width)
    {
        var column = view.Columns.AddVisible(fieldName, caption);
        column.Width = width;
        column.OptionsColumn.AllowEdit = false;
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _lifetime.Cancel();
        base.OnHandleDestroyed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _lifetime.Cancel();
            CloseOverlay();
            _lifetime.Dispose();
        }

        base.Dispose(disposing);
    }
}
