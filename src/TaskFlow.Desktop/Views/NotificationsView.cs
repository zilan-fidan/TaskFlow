using DevExpress.Utils;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Columns;
using DevExpress.XtraGrid.Views.Base;
using DevExpress.XtraGrid.Views.Grid;
using DevExpress.XtraSplashScreen;
using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Notifications;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Desktop.Session;
using TaskFlow.Desktop.Ui;
using TaskFlow.Infrastructure.DependencyInjection;

namespace TaskFlow.Desktop.Views;

/// <summary>
/// Bildirim ekranı: oturumdaki kullanıcının servis tarafından üretilmiş bildirimlerini yeniden eskiye listeler,
/// okundu/okunmadı işaretler. Bildirim oluşturmaz ve silmez. Her servis çağrısı ayrı bir DI scope'unda ve arka
/// planda çalışır; aynı anda tek işlem yürür, ekran kapanınca bekleyen işlem iptal edilir.
/// <see cref="NotificationCenter.NotificationsChanged"/> geldiğinde liste güvenle yenilenir (işlem sürüyorsa
/// işlem bitince bir kez).
/// </summary>
public sealed class NotificationsView : XtraUserControl
{
    private const string LoadErrorMessage = "Bildirimler yüklenemedi. Yenile düğmesiyle tekrar deneyebilirsiniz.";
    private const string UnexpectedErrorMessage = "Beklenmeyen bir hata oluştu. Lütfen tekrar deneyin.";
    private const string NoNotificationsMessage =
        "Henüz bildiriminiz yok. Teslim tarihi yaklaşan veya geciken görevler ve Kanban'daki durum değişiklikleri burada görünür.";
    private const string NoUnreadMessage = "Okunmamış bildiriminiz yok.";
    private const string RefreshText = "Yeni&le";

    private static readonly StringFormat BadgeTextFormat = new()
    {
        Alignment = StringAlignment.Center,
        LineAlignment = StringAlignment.Center,
        Trimming = StringTrimming.EllipsisCharacter,
        FormatFlags = StringFormatFlags.NoWrap
    };

    private readonly ScopedOperationRunner _operations;
    private readonly CurrentUserSession _session;
    private readonly NotificationCenter? _notifications;
    private readonly CancellationTokenSource _lifetime = new();

    private readonly CheckButton _allFilter;
    private readonly CheckButton _unreadFilter;
    private readonly LabelControl _count;
    private readonly SimpleButton _markReadButton;
    private readonly SimpleButton _markUnreadButton;
    private readonly SimpleButton _markAllButton;
    private readonly SimpleButton _refreshButton;
    private readonly Panel _banner;
    private readonly LabelControl _bannerText;
    private readonly GridControl _grid;
    private readonly GridView _gridView;
    private readonly GridColumn _typeColumn;
    private readonly GridColumn _readColumn;

    private List<NotificationRow> _allRows = [];
    private bool _isBusy;
    private bool _hasLoaded;
    private bool _reloadPending;
    private IOverlaySplashScreenHandle? _overlay;

    public NotificationsView(ScopedOperationRunner operations, CurrentUserSession session, NotificationCenter? notifications = null)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _notifications = notifications;

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Appearance.BackColor = UiPalette.Surface;
        Appearance.Options.UseBackColor = true;

        _allFilter = CreateFilterButton("&Tümü");
        _unreadFilter = CreateFilterButton("&Okunmamışlar");
        _allFilter.Checked = true;

        _count = UiFactory.CreateText(string.Empty, UiPalette.Small, UiPalette.Muted, new Padding(8, 0, 12, 0));
        _count.Dock = DockStyle.None;
        _count.AutoSizeMode = LabelAutoSizeMode.Default;
        _count.Anchor = AnchorStyles.Left;

        _markReadButton = CreateToolbarButton("Okundu &İşaretle", 140);
        _markUnreadButton = CreateToolbarButton("Okunmadı İş&aretle", 150);
        _markAllButton = CreateToolbarButton("Tümünü Okundu İşaretle", 190);
        _refreshButton = CreateToolbarButton(RefreshText, 100);
        _refreshButton.Margin = new Padding(0);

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

        (_grid, _gridView, _typeColumn, _readColumn) = CreateGrid();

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
        root.Controls.Add(CreateHeader(), 0, 0);
        root.Controls.Add(CreateToolbar(), 0, 1);
        root.Controls.Add(_banner, 0, 2);
        var card = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(1) };
        card.Controls.Add(_grid);
        root.Controls.Add(card, 0, 3);
        Controls.Add(root);

        _allFilter.CheckedChanged += OnFilterChanged;
        _unreadFilter.CheckedChanged += OnFilterChanged;
        _markReadButton.Click += async (_, _) => await SetReadStateAsync(read: true);
        _markUnreadButton.Click += async (_, _) => await SetReadStateAsync(read: false);
        _markAllButton.Click += async (_, _) => await MarkAllAsReadAsync();
        _refreshButton.Click += async (_, _) => await RefreshAsync();
        if (_notifications is not null)
        {
            _notifications.NotificationsChanged += OnNotificationsChanged;
        }

        UpdateActionState();
        ResumeLayout(false);
        PerformLayout();
    }

    private bool IsAlive => !IsDisposed && !Disposing && !_lifetime.IsCancellationRequested;

    private NotificationRow? SelectedRow => _gridView.GetFocusedRow() as NotificationRow;

    private bool UnreadOnly => _unreadFilter.Checked;

    /// <summary>Bildirimleri yeniden yükler. Başka bir işlem sürerken yapılan çağrılar yok sayılır.</summary>
    public Task RefreshAsync() => RunExclusiveAsync(async token =>
    {
        HideBanner();
        await LoadAsync(SelectedRow?.Id, token);
    });

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            _ = RefreshAsync();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F5)
        {
            _ = RefreshAsync();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>Yeni bildirim oluşmuş olabilir: işlem sürmüyorsa hemen, sürüyorsa işlem bitince yenilenir.</summary>
    private void OnNotificationsChanged(object? sender, EventArgs e)
    {
        if (!IsAlive)
        {
            return;
        }

        if (_isBusy)
        {
            _reloadPending = true;
            return;
        }

        _ = RunExclusiveAsync(token => LoadAsync(SelectedRow?.Id, token));
    }

    private async Task LoadAsync(Guid? focusId, CancellationToken token)
    {
        SetOverlay(true);
        var userId = _session.RequireUser().Id;
        var result = await _operations.RunInBackgroundAsync<INotificationService, ServiceResult<IReadOnlyList<NotificationDto>>>(
            (notifications, ct) => notifications.GetNotificationsAsync(userId, unreadOnly: false, ct),
            token);
        if (!IsAlive)
        {
            return;
        }

        if (!result.IsSuccess || result.Value is null)
        {
            ShowBanner(result.ErrorMessage ?? LoadErrorMessage, isError: true);
            return;
        }

        // Servis yeniden eskiye döndürür; aynı düzen burada da korunur.
        _allRows = result.Value
            .OrderByDescending(notification => notification.CreatedAtUtc)
            .Select(NotificationRow.From)
            .ToList();
        _hasLoaded = true;
        ApplyFilter(focusId);
    }

    private Task SetReadStateAsync(bool read) => RunExclusiveAsync(async token =>
    {
        if (SelectedRow is not { } row || row.IsRead == read)
        {
            return;
        }

        HideBanner();
        var userId = _session.RequireUser().Id;
        var notificationId = row.Id;
        var result = await _operations.RunInBackgroundAsync<INotificationService, ServiceResult<NotificationDto>>(
            (notifications, ct) => read
                ? notifications.MarkAsReadAsync(userId, notificationId, ct)
                : notifications.MarkAsUnreadAsync(userId, notificationId, ct),
            token);
        if (!IsAlive)
        {
            return;
        }

        if (result.IsSuccess && result.Value is { } updated)
        {
            var index = _allRows.FindIndex(item => item.Id == updated.Id);
            if (index >= 0)
            {
                _allRows[index] = NotificationRow.From(updated);
            }

            ApplyFilter(updated.Id);
        }
        else
        {
            ShowBanner(result.ErrorMessage ?? UnexpectedErrorMessage, isError: true);
            await LoadAsync(focusId: null, token);
        }

        _notifications?.RequestUnreadCountRefresh();
    });

    private Task MarkAllAsReadAsync() => RunExclusiveAsync(async token =>
    {
        if (_allRows.All(row => row.IsRead))
        {
            return;
        }

        HideBanner();
        var userId = _session.RequireUser().Id;
        var result = await _operations.RunInBackgroundAsync<INotificationService, ServiceResult<int>>(
            (notifications, ct) => notifications.MarkAllAsReadAsync(userId, ct),
            token);
        if (!IsAlive)
        {
            return;
        }

        if (result.IsSuccess)
        {
            await LoadAsync(SelectedRow?.Id, token);
            if (IsAlive)
            {
                ShowBanner(result.Value == 1 ? "1 bildirim okundu olarak işaretlendi." : $"{result.Value} bildirim okundu olarak işaretlendi.", isError: false);
            }
        }
        else
        {
            ShowBanner(result.ErrorMessage ?? UnexpectedErrorMessage, isError: true);
        }

        _notifications?.RequestUnreadCountRefresh();
    });

    /// <summary>
    /// Ortak koruma: aynı anda tek işlem, işlem sürerken eylem düğmeleri kapalı, ekran kapanınca iptal, beklenmeyen
    /// hatalarda Türkçe mesaj. İşlem sırasında yeni bildirim haberi geldiyse işlem bitince liste bir kez yenilenir.
    /// </summary>
    private async Task RunExclusiveAsync(Func<CancellationToken, Task> operation)
    {
        if (_isBusy || !IsAlive)
        {
            return;
        }

        SetBusy(true);
        try
        {
            await operation(_lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            if (IsAlive)
            {
                ShowBanner(_hasLoaded ? UnexpectedErrorMessage : LoadErrorMessage, isError: true);
            }
        }
        finally
        {
            if (IsAlive)
            {
                SetBusy(false);
                if (_reloadPending)
                {
                    _reloadPending = false;
                    BeginInvoke(new Action(() => OnNotificationsChanged(this, EventArgs.Empty)));
                }
            }
            else
            {
                _isBusy = false;
            }
        }
    }

    private void SetBusy(bool isBusy)
    {
        _isBusy = isBusy;
        if (!isBusy)
        {
            SetOverlay(false);
        }

        UpdateActionState();
    }

    private void SetOverlay(bool visible)
    {
        if (visible && _overlay is null && IsHandleCreated)
        {
            _overlay = SplashScreenManager.ShowOverlayForm(this);
        }
        else if (!visible && _overlay is not null)
        {
            SplashScreenManager.CloseOverlayForm(_overlay);
            _overlay = null;
        }

        UseWaitCursor = visible;
        _refreshButton.Text = visible ? "Yükleniyor…" : RefreshText;
    }

    private void UpdateActionState()
    {
        var row = SelectedRow;
        _refreshButton.Enabled = !_isBusy;
        _allFilter.Enabled = !_isBusy;
        _unreadFilter.Enabled = !_isBusy;
        _markReadButton.Enabled = !_isBusy && row is { IsRead: false };
        _markUnreadButton.Enabled = !_isBusy && row is { IsRead: true };
        _markAllButton.Enabled = !_isBusy && _allRows.Any(item => !item.IsRead);
    }

    private void OnFilterChanged(object? sender, EventArgs e)
    {
        if (sender is CheckButton { Checked: true })
        {
            ApplyFilter(SelectedRow?.Id);
        }
    }

    private void ApplyFilter(Guid? focusId)
    {
        var rows = UnreadOnly ? _allRows.Where(row => !row.IsRead).ToList() : _allRows;

        _gridView.BeginUpdate();
        try
        {
            _grid.DataSource = rows;
            if (focusId is { } id)
            {
                var index = rows.FindIndex(row => row.Id == id);
                if (index >= 0)
                {
                    _gridView.FocusedRowHandle = _gridView.GetRowHandle(index);
                }
            }
        }
        finally
        {
            _gridView.EndUpdate();
        }

        var unread = _allRows.Count(row => !row.IsRead);
        _count.Text = _hasLoaded ? $"{unread} okunmamış · toplam {_allRows.Count}" : string.Empty;
        _gridView.Invalidate();
        UpdateActionState();
    }

    private void ShowBanner(string message, bool isError)
    {
        _bannerText.Text = message;
        _bannerText.Appearance.ForeColor = isError ? UiPalette.Error : UiPalette.Navy;
        _banner.BackColor = isError ? UiPalette.ErrorBackground : UiPalette.InfoBackground;
        _banner.Visible = true;
    }

    private void HideBanner() => _banner.Visible = false;

    private static CheckButton CreateFilterButton(string text) => new()
    {
        Text = text,
        AutoSize = false,
        Size = new Size(120, 34),
        Anchor = AnchorStyles.Left,
        Margin = new Padding(0, 0, 6, 0),
        GroupIndex = 1
    };

    private static SimpleButton CreateToolbarButton(string text, int width) => new()
    {
        Text = text,
        AutoSize = false,
        Size = new Size(width, 34),
        Anchor = AnchorStyles.Right,
        Margin = new Padding(0, 0, 8, 0)
    };

    private static TableLayoutPanel CreateHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0, 0, 12, 14),
            BackColor = Color.Transparent
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.Controls.Add(UiFactory.CreateText("Bildirimler", UiPalette.PageTitle, UiPalette.Navy, new Padding(0)), 0, 0);
        header.Controls.Add(UiFactory.CreateText(
            "Teslim tarihi hatırlatmaları ve görev durum değişiklikleri. Hatırlatmalar uygulama açıkken dakikada bir kontrol edilir.",
            UiPalette.Subtitle, UiPalette.Muted, new Padding(0, 2, 0, 0)), 0, 1);
        return header;
    }

    private TableLayoutPanel CreateToolbar()
    {
        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 8,
            RowCount = 1,
            Margin = new Padding(0, 0, 12, 12),
            BackColor = Color.Transparent
        };
        for (var i = 0; i < 8; i++)
        {
            toolbar.ColumnStyles.Add(i == 3 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
        }

        toolbar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        toolbar.Controls.Add(_allFilter, 0, 0);
        toolbar.Controls.Add(_unreadFilter, 1, 0);
        toolbar.Controls.Add(_count, 2, 0);
        toolbar.Controls.Add(new Panel { Width = 1, Height = 1, Margin = new Padding(0), BackColor = Color.Transparent }, 3, 0);
        toolbar.Controls.Add(_markReadButton, 4, 0);
        toolbar.Controls.Add(_markUnreadButton, 5, 0);
        toolbar.Controls.Add(_markAllButton, 6, 0);
        toolbar.Controls.Add(_refreshButton, 7, 0);
        return toolbar;
    }

    private (GridControl Grid, GridView View, GridColumn Type, GridColumn Read) CreateGrid()
    {
        var grid = new GridControl { Dock = DockStyle.Fill, AccessibleName = "Bildirimler" };
        var view = new GridView(grid);
        grid.MainView = view;
        grid.ViewCollection.Add(view);

        view.OptionsBehavior.AutoPopulateColumns = false;
        view.OptionsBehavior.Editable = false;
        view.OptionsBehavior.ReadOnly = true;
        view.OptionsView.ShowGroupPanel = false;
        view.OptionsView.ShowIndicator = false;
        view.OptionsView.ColumnAutoWidth = true;
        view.OptionsView.ShowVerticalLines = DefaultBoolean.False;
        view.OptionsCustomization.AllowGroup = false;
        view.OptionsCustomization.AllowFilter = false;
        view.OptionsCustomization.AllowSort = false;
        view.OptionsMenu.EnableColumnMenu = false;
        view.OptionsSelection.MultiSelect = false;
        view.OptionsSelection.EnableAppearanceFocusedCell = false;
        view.OptionsFind.AllowFindPanel = false;
        view.FocusRectStyle = DrawFocusRectStyle.RowFocus;
        view.Appearance.Row.Font = UiPalette.Body;
        view.Appearance.Row.Options.UseFont = true;
        view.Appearance.HeaderPanel.Font = UiPalette.Label;
        view.Appearance.HeaderPanel.Options.UseFont = true;
        view.RowHeight = 36;

        AddColumn(view, nameof(NotificationRow.Title), "Başlık", 200);
        AddColumn(view, nameof(NotificationRow.Message), "Mesaj", 340);
        var type = AddColumn(view, nameof(NotificationRow.TypeText), "Tür", 170);
        AddColumn(view, nameof(NotificationRow.DueAt), "Teslim tarihi", 130);
        AddColumn(view, nameof(NotificationRow.CreatedAt), "Oluşturulma", 130);
        var read = AddColumn(view, nameof(NotificationRow.ReadText), "Durum", 100);

        view.FocusedRowChanged += (_, _) => UpdateActionState();
        view.DoubleClick += async (_, _) =>
        {
            if (view.CalcHitInfo(grid.PointToClient(MousePosition)).InRow && SelectedRow is { IsRead: false })
            {
                await SetReadStateAsync(read: true);
            }
        };
        view.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && e.Modifiers == Keys.None && SelectedRow is { IsRead: false })
            {
                e.Handled = true;
                await SetReadStateAsync(read: true);
            }
        };
        view.RowCellStyle += (_, e) => StyleUnreadCell(view, e);
        view.CustomDrawCell += (_, e) => DrawTypeBadge(view, e);
        view.CustomDrawEmptyForeground += (_, e) =>
        {
            if (!_hasLoaded || view.RowCount > 0)
            {
                return;
            }

            e.Appearance.Font = UiPalette.Body;
            e.Appearance.ForeColor = UiPalette.Muted;
            e.Appearance.TextOptions.HAlignment = HorzAlignment.Center;
            e.Appearance.TextOptions.VAlignment = VertAlignment.Center;
            e.Appearance.TextOptions.WordWrap = WordWrap.Wrap;
            e.Appearance.DrawString(e.Cache, _allRows.Count == 0 ? NoNotificationsMessage : NoUnreadMessage, e.Bounds);
            e.Handled = true;
        };

        return (grid, view, type, read);
    }

    /// <summary>Okunmamış bildirimler kalın ve vurgulu zeminle; durum sütunu mavi gösterilir.</summary>
    private void StyleUnreadCell(GridView view, RowCellStyleEventArgs e)
    {
        if (view.GetRow(e.RowHandle) is not NotificationRow row)
        {
            return;
        }

        if (!row.IsRead)
        {
            e.Appearance.Font = UiPalette.Label;
            e.Appearance.BackColor = UiPalette.InfoBackground;
            if (e.Column == _readColumn)
            {
                e.Appearance.ForeColor = UiPalette.Blue;
            }
        }
        else
        {
            e.Appearance.ForeColor = e.Column == _readColumn ? UiPalette.Muted : e.Appearance.ForeColor;
        }
    }

    /// <summary>Tür sütununu renkli rozet olarak çizer.</summary>
    private void DrawTypeBadge(GridView view, RowCellCustomDrawEventArgs e)
    {
        if (e.Column != _typeColumn || view.GetRow(e.RowHandle) is not NotificationRow row)
        {
            return;
        }

        var (fore, back) = NotificationBadges.Colors(row.Type);
        var text = e.DisplayText;
        e.DisplayText = string.Empty;
        e.DefaultDraw();

        var paddingX = _grid.LogicalToDeviceUnits(10);
        var paddingY = _grid.LogicalToDeviceUnits(3);
        var inset = _grid.LogicalToDeviceUnits(6);
        var textSize = e.Cache.CalcTextSize(text, UiPalette.Badge).ToSize();
        var width = Math.Min(textSize.Width + (paddingX * 2), Math.Max(0, e.Bounds.Width - (inset * 2)));
        var height = Math.Min(textSize.Height + (paddingY * 2), e.Bounds.Height);
        var badge = new Rectangle(e.Bounds.X + inset, e.Bounds.Y + ((e.Bounds.Height - height) / 2), width, height);

        e.Cache.FillRectangle(e.Cache.GetSolidBrush(back), badge);
        e.Cache.DrawString(text, UiPalette.Badge, e.Cache.GetSolidBrush(fore), badge, BadgeTextFormat);
        e.Handled = true;
    }

    private static GridColumn AddColumn(GridView view, string fieldName, string caption, int width)
    {
        var column = view.Columns.AddVisible(fieldName, caption);
        column.Width = width;
        column.OptionsColumn.AllowEdit = false;
        return column;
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
            if (_notifications is not null)
            {
                // Koordinatör ekrandan uzun yaşar: abonelik bırakılmazsa kapatılan ekran bellekte kalır.
                _notifications.NotificationsChanged -= OnNotificationsChanged;
            }

            if (_overlay is not null)
            {
                SplashScreenManager.CloseOverlayForm(_overlay);
                _overlay = null;
            }

            _allFilter.CheckedChanged -= OnFilterChanged;
            _unreadFilter.CheckedChanged -= OnFilterChanged;
            _lifetime.Dispose();
        }

        base.Dispose(disposing);
    }
}
