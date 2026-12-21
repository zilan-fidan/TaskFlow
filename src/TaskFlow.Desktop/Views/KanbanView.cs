using DevExpress.Utils;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;
using DevExpress.XtraEditors.TableLayout;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Columns;
using DevExpress.XtraGrid.Views.Tile;
using DevExpress.XtraSplashScreen;
using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Kanban;
using TaskFlow.Application.DTOs.Projects;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Desktop.Forms;
using TaskFlow.Desktop.Session;
using TaskFlow.Desktop.Ui;
using TaskFlow.Domain.Enums;
using TaskFlow.Infrastructure.DependencyInjection;

namespace TaskFlow.Desktop.Views;

/// <summary>
/// Seçilen projenin Kanban panosu (DevExpress TileView, Kanban yerleşimi). Pano her zaman IKanbanService'in
/// döndürdüğü DTO'dan yeniden oluşturulur; arayüz listesi kalıcı kaynak değildir.
/// <para>
/// Sürükle-bırak: TileView'in yerleşik sürüklemesi kullanılır, ancak <see cref="TileView.BeforeItemDrop"/>
/// içinde <c>Handled = true</c> ile yerleşik veri değişikliği her zaman engellenir. Hedef sütun
/// <c>NewKanbanGroup</c>'tan, hedef konum <c>TargetIndexInGroup</c>'tan alınır. DevExpress 26.2.3'te bu indeks,
/// sürüklenen kart henüz sütundayken (hedef kartın gruptaki görünür indeksi + "arkasına" ise 1) hesaplanır;
/// <see cref="KanbanPositionCalculator"/> bunu servisin beklediği "kart çıkarıldıktan sonraki" konuma çevirir.
/// Taşıma IKanbanService.MoveWorkItemAsync ile yapılır; başarıda dönen pano, başarısızlıkta yeniden yüklenen
/// (o da olmazsa son güvenilir) pano gösterilir. Durum değişikliği bildirimi serviste oluşturulur.
/// </para>
/// Aynı anda tek işlem çalışır; işlem sürerken sürükleme, proje değiştirme ve yenileme engellenir.
/// Ekran kapanınca bekleyen işlem iptal edilir.
/// </summary>
public sealed class KanbanView : XtraUserControl
{
    private const string LoadErrorMessage = "Kanban panosu yüklenemedi. Yenile düğmesiyle tekrar deneyebilirsiniz.";
    private const string MoveErrorMessage = "Görev taşınamadı. Pano güncel hâliyle yeniden yüklendi.";
    private const string UnexpectedErrorMessage = "Beklenmeyen bir hata oluştu. Lütfen tekrar deneyin.";
    private const string NoProjectsMessage =
        "Kanban panosunu kullanmak için önce bir proje oluşturun." + "\n" +
        "Sol menüden Projeler ekranına geçerek yeni bir proje ekleyebilirsiniz.";
    private const string EmptyBoardMessage =
        "Bu projede henüz görev yok. \"Yeni Görev\" ile ilk görevi ekleyin; kartları sütunlar arasında sürükleyebilirsiniz.";
    private const string RefreshText = "Yeni&le";

    private const string TitleElement = "title";
    private const string DescriptionElement = "description";
    private const string PriorityElement = "priority";
    private const string DueElement = "due";

    private static readonly WorkItemStatus[] Statuses = Enum.GetValues<WorkItemStatus>();

    private readonly ScopedOperationRunner _operations;
    private readonly CurrentUserSession _session;
    private readonly NotificationCenter? _notifications;
    private readonly CancellationTokenSource _lifetime = new();

    private readonly ComboBoxEdit _projectSelector;
    private readonly SimpleButton _newButton;
    private readonly SimpleButton _editButton;
    private readonly SimpleButton _moveButton;
    private readonly SimpleButton _refreshButton;
    private readonly Panel _banner;
    private readonly LabelControl _bannerText;
    private readonly CardPanel _boardCard;
    private readonly CardPanel _emptyState;
    private readonly GridControl _grid;
    private readonly TileView _tileView;
    private readonly Dictionary<WorkItemStatus, KanbanGroup> _groups = [];

    private IReadOnlyList<ProjectOption> _projects = [];
    private KanbanBoardDto? _board;
    private List<KanbanCardRow> _rows = [];
    private ContextMenuStrip? _menu;
    private bool _isBusy;
    private bool _suppressProjectChange;
    private IOverlaySplashScreenHandle? _overlay;

    /// <param name="notifications">Durum değişikliğiyle oluşan bildirimlerin sayaca yansıması için (isteğe bağlı).</param>
    public KanbanView(ScopedOperationRunner operations, CurrentUserSession session, NotificationCenter? notifications = null)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _notifications = notifications;

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Appearance.BackColor = UiPalette.Surface;
        Appearance.Options.UseBackColor = true;

        _newButton = UiFactory.CreatePrimaryButton("&Yeni Görev");
        _newButton.Dock = DockStyle.None;
        _newButton.AutoSize = false;
        _newButton.Size = new Size(150, 40);
        _newButton.Anchor = AnchorStyles.Right;
        _newButton.Margin = new Padding(0);

        _projectSelector = new ComboBoxEdit
        {
            Width = 260,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 8, 0),
            AccessibleName = "Proje seçimi"
        };
        _projectSelector.Properties.TextEditStyle = TextEditStyles.DisableTextEditor;
        _projectSelector.Properties.DropDownRows = 12;
        _projectSelector.Properties.NullValuePrompt = "Proje seçin";
        _projectSelector.Properties.Appearance.Font = UiPalette.Body;
        _projectSelector.Properties.Appearance.Options.UseFont = true;

        _refreshButton = CreateToolbarButton(RefreshText);
        _editButton = CreateToolbarButton("&Düzenle");
        _moveButton = CreateToolbarButton("&Taşı…");
        _moveButton.Margin = new Padding(0);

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

        (_grid, _tileView) = CreateBoard();
        _boardCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(1) };
        _boardCard.Controls.Add(_grid);
        _emptyState = CreateEmptyState();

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

        var content = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0), BackColor = Color.Transparent };
        content.Controls.Add(_boardCard);
        content.Controls.Add(_emptyState);
        root.Controls.Add(content, 0, 3);
        Controls.Add(root);

        _newButton.Click += async (_, _) => await CreateWorkItemAsync();
        _editButton.Click += async (_, _) => await EditFocusedAsync();
        _moveButton.Click += (_, _) => ShowMoveMenu(_moveButton, new Point(0, _moveButton.Height));
        _refreshButton.Click += async (_, _) => await RefreshAsync();
        _projectSelector.SelectedIndexChanged += OnProjectChanged;

        ShowEmptyState(false);
        UpdateActionState();
        ResumeLayout(false);
        PerformLayout();
    }

    private bool IsAlive => !IsDisposed && !Disposing && !_lifetime.IsCancellationRequested;

    private Guid? SelectedProjectId => (_projectSelector.SelectedItem as ProjectOption)?.Id;

    private KanbanCardRow? FocusedCard => _tileView.GetFocusedRow() as KanbanCardRow;

    /// <summary>Projeleri ve seçili projenin panosunu yeniden yükler.</summary>
    public Task RefreshAsync() => RunExclusiveAsync(async token =>
    {
        HideBanner();
        await LoadProjectsAndBoardAsync(FocusedCard?.Id, token);
    });

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            _ = RefreshAsync();
        }
    }

    /// <summary>
    /// Klavye ile taşıma (kart odaktayken): Ctrl+←/→ önceki/sonraki sütunun sonuna, Ctrl+↑/↓ sütun içinde
    /// bir sıra, Enter düzenle, Shift+F10 veya Menü tuşu taşıma menüsü. Ctrl+N yeni görev, F5 yenile.
    /// </summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.N:
                _ = CreateWorkItemAsync();
                return true;
            case Keys.F5:
                _ = RefreshAsync();
                return true;
        }

        if (_grid.ContainsFocus && FocusedCard is { } card)
        {
            switch (keyData)
            {
                case Keys.Control | Keys.Left:
                    _ = MoveToAdjacentColumnAsync(card, -1);
                    return true;
                case Keys.Control | Keys.Right:
                    _ = MoveToAdjacentColumnAsync(card, +1);
                    return true;
                case Keys.Control | Keys.Up:
                    _ = MoveWithinColumnAsync(card, up: true);
                    return true;
                case Keys.Control | Keys.Down:
                    _ = MoveWithinColumnAsync(card, up: false);
                    return true;
                case Keys.Enter:
                    _ = EditFocusedAsync();
                    return true;
                case Keys.Shift | Keys.F10:
                case Keys.Apps:
                    ShowMoveMenu(_grid, new Point(_grid.Width / 3, _grid.Height / 4));
                    return true;
            }
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---------------------------------------------------------------- Yükleme

    private async Task LoadProjectsAndBoardAsync(Guid? focusId, CancellationToken token)
    {
        SetOverlay(true);
        var ownerId = _session.RequireUser().Id;
        var projectsResult = await _operations.RunInBackgroundAsync<IProjectService, ServiceResult<IReadOnlyList<ProjectDto>>>(
            (projects, ct) => projects.GetProjectsAsync(ownerId, ct),
            token);
        if (!IsAlive)
        {
            return;
        }

        if (!projectsResult.IsSuccess || projectsResult.Value is null)
        {
            ShowBanner(projectsResult.ErrorMessage ?? LoadErrorMessage, isError: true);
            return;
        }

        _projects = projectsResult.Value
            .Select(project => new ProjectOption(project.Id, project.Name))
            .OrderBy(project => project.Name, StringComparer.Create(UiFormats.Culture, ignoreCase: true))
            .ToList();
        PopulateProjectSelector(SelectedProjectId ?? _board?.ProjectId);

        if (SelectedProjectId is not { } projectId)
        {
            ClearBoard();
            ShowEmptyState(true);
            return;
        }

        ShowEmptyState(false);
        await LoadBoardAsync(projectId, focusId, token);
    }

    /// <summary>Panoyu servisten alır ve yeniden oluşturur. Başarısızsa false döner (son güvenilir pano kalır).</summary>
    private async Task<bool> LoadBoardAsync(Guid projectId, Guid? focusId, CancellationToken token)
    {
        SetOverlay(true);
        var ownerId = _session.RequireUser().Id;
        var result = await _operations.RunInBackgroundAsync<IKanbanService, ServiceResult<KanbanBoardDto>>(
            (kanban, ct) => kanban.GetBoardAsync(ownerId, projectId, ct),
            token);
        if (!IsAlive)
        {
            return false;
        }

        if (result.IsSuccess && result.Value is not null)
        {
            Bind(result.Value, focusId);
            return true;
        }

        ShowBanner(result.ErrorMessage ?? LoadErrorMessage, isError: true);
        if (result.Status == ServiceResultStatus.NotFound)
        {
            // Proje başka bir yerden silinmiş olabilir.
            ClearBoard();
        }

        return false;
    }

    /// <summary>Panoyu DTO'dan yeniden oluşturur: sütun başlıkları, kart sırası ve odak.</summary>
    private void Bind(KanbanBoardDto board, Guid? focusId)
    {
        _board = board;
        var nowUtc = DateTime.UtcNow;
        _rows = Statuses
            .SelectMany(status => ColumnItems(board, status).Select((item, index) => KanbanCardRow.From(item, index, nowUtc)))
            .ToList();

        foreach (var status in Statuses)
        {
            _groups[status].Caption = $"{status.ToTurkish()}  ({ColumnItems(board, status).Count})";
        }

        _tileView.BeginUpdate();
        try
        {
            _grid.DataSource = _rows;
            FocusCard(focusId);
        }
        finally
        {
            _tileView.EndUpdate();
        }

        if (_rows.Count == 0)
        {
            ShowBanner(EmptyBoardMessage, isError: false);
        }

        UpdateActionState();
    }

    private void ClearBoard()
    {
        _board = null;
        _rows = [];
        foreach (var status in Statuses)
        {
            _groups[status].Caption = status.ToTurkish();
        }

        _grid.DataSource = _rows;
        UpdateActionState();
    }

    private static IReadOnlyList<Application.DTOs.WorkItems.WorkItemDto> ColumnItems(KanbanBoardDto board, WorkItemStatus status) =>
        board.Columns.FirstOrDefault(column => column.Status == status)?.WorkItems ?? [];

    private int ColumnCount(WorkItemStatus status) => _board is null ? 0 : ColumnItems(_board, status).Count;

    private void FocusCard(Guid? id)
    {
        if (id is null)
        {
            return;
        }

        var index = _rows.FindIndex(row => row.Id == id);
        if (index >= 0)
        {
            _tileView.FocusedRowHandle = _tileView.GetRowHandle(index);
        }
    }

    // ---------------------------------------------------------------- Taşıma

    /// <summary>
    /// TileView bırakma olayı. Yerleşik veri değişikliği her durumda engellenir; geçerli bir taşıma varsa
    /// servis çağrısı sürükleme tamamlandıktan sonra başlatılır (olay içinde veri kaynağı değiştirilmez).
    /// </summary>
    private void OnBeforeItemDrop(object? sender, BeforeItemDropEventArgs e)
    {
        e.Handled = true;

        if (_isBusy || _board is null || _tileView.GetRow(e.RowHandle) is not KanbanCardRow card)
        {
            return;
        }

        var targetValue = e.NewKanbanGroup?.GroupValue ?? e.NewGroupColumnValue;
        if (targetValue is not WorkItemStatus targetStatus)
        {
            return;
        }

        var sameColumn = targetStatus == card.Status;
        var position = KanbanPositionCalculator.FromDropIndex(
            sameColumn, card.IndexInColumn, e.TargetIndexInGroup, ColumnCount(targetStatus));
        if (KanbanPositionCalculator.IsNoOp(sameColumn, card.IndexInColumn, position))
        {
            return;
        }

        BeginInvoke(new Action(() => _ = MoveAsync(card.Id, targetStatus, position)));
    }

    private void OnBeforeItemDrag(object? sender, BeforeItemDragEventArgs e)
    {
        if (_isBusy)
        {
            e.Cancel = true;
        }
    }

    private Task MoveToAdjacentColumnAsync(KanbanCardRow card, int direction)
    {
        var index = Array.IndexOf(Statuses, card.Status) + direction;
        return index < 0 || index >= Statuses.Length
            ? Task.CompletedTask
            : MoveToColumnAsync(card, Statuses[index]);
    }

    private Task MoveToColumnAsync(KanbanCardRow card, WorkItemStatus targetStatus)
    {
        if (targetStatus == card.Status)
        {
            return Task.CompletedTask;
        }

        var position = KanbanPositionCalculator.ToEnd(sameColumn: false, ColumnCount(targetStatus));
        return MoveAsync(card.Id, targetStatus, position);
    }

    private Task MoveWithinColumnAsync(KanbanCardRow card, bool up)
    {
        var count = ColumnCount(card.Status);
        if (card.IndexInColumn >= count)
        {
            return Task.CompletedTask;
        }

        var position = up
            ? KanbanPositionCalculator.MoveUp(card.IndexInColumn, count)
            : KanbanPositionCalculator.MoveDown(card.IndexInColumn, count);
        return position is { } p ? MoveAsync(card.Id, card.Status, p) : Task.CompletedTask;
    }

    private Task MoveToEdgeAsync(KanbanCardRow card, bool toStart)
    {
        var count = ColumnCount(card.Status);
        if (card.IndexInColumn >= count)
        {
            return Task.CompletedTask;
        }

        var position = toStart ? 0 : KanbanPositionCalculator.ToEnd(sameColumn: true, count);
        return KanbanPositionCalculator.IsNoOp(true, card.IndexInColumn, position)
            ? Task.CompletedTask
            : MoveAsync(card.Id, card.Status, position);
    }

    /// <summary>
    /// Görevi servis üzerinden taşır. Başarıda servisin döndürdüğü pano gösterilir; başarısızlıkta veya hata
    /// durumunda pano yeniden yüklenir, o da başarısız olursa son güvenilir DTO'dan yeniden oluşturulur.
    /// </summary>
    private Task MoveAsync(Guid workItemId, WorkItemStatus targetStatus, int targetPosition) => RunExclusiveAsync(async token =>
    {
        if (_board is not { } board)
        {
            return;
        }

        HideBanner();
        var ownerId = _session.RequireUser().Id;
        var request = new MoveWorkItemRequest { TargetStatus = targetStatus, TargetPosition = targetPosition };
        var sourceStatus = _rows.FirstOrDefault(row => row.Id == workItemId)?.Status;

        ServiceResult<KanbanBoardDto>? result = null;
        try
        {
            result = await _operations.RunInBackgroundAsync<IKanbanService, ServiceResult<KanbanBoardDto>>(
                (kanban, ct) => kanban.MoveWorkItemAsync(ownerId, workItemId, request, ct),
                token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
        {
            // Sonuç bilinmiyor: veritabanındaki güncel durumu yükle.
        }

        if (!IsAlive)
        {
            return;
        }

        if (result is { IsSuccess: true, Value: not null })
        {
            Bind(result.Value, workItemId);
            if (sourceStatus != targetStatus)
            {
                // KanbanService durum değişikliği bildirimini oluşturdu; sayaç ve açık bildirim ekranı güncellenir.
                _notifications?.NotifyNotificationsChanged();
            }

            return;
        }

        // Sonuç bilinmiyorsa (istisna) taşıma kaydedilmiş olabilir; sayaç yeniden sorgulanır.
        if (result is null)
        {
            _notifications?.RequestUnreadCountRefresh();
        }

        var reloaded = await LoadBoardAsync(board.ProjectId, workItemId, token);
        if (!IsAlive)
        {
            return;
        }

        if (!reloaded && _board is { } trusted)
        {
            Bind(trusted, workItemId);
        }

        var message = result?.ErrorMessage is { } serviceMessage
            ? serviceMessage + (reloaded ? " Pano güncel hâliyle yeniden yüklendi." : string.Empty)
            : reloaded ? MoveErrorMessage : UnexpectedErrorMessage;
        ShowBanner(message, isError: true);
    });

    // ---------------------------------------------------------------- Kart işlemleri

    private Task CreateWorkItemAsync() => RunExclusiveAsync(async token =>
    {
        if (_projects.Count == 0)
        {
            XtraMessageBox.Show(
                FindForm(),
                "Görev oluşturabilmek için önce en az bir projeniz olmalıdır." + Environment.NewLine +
                "Sol menüden Projeler ekranına geçerek yeni bir proje oluşturabilirsiniz.",
                "Proje Bulunamadı",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        using var editor = WorkItemEditorForm.ForCreate(_operations, _session, _projects, SelectedProjectId);
        if (editor.ShowDialog(FindForm()) != DialogResult.OK || editor.SavedWorkItem is null || !IsAlive)
        {
            return;
        }

        var saved = editor.SavedWorkItem;
        if (saved.ProjectId != SelectedProjectId)
        {
            // Görev başka bir projeye eklendiyse o projenin panosuna geç.
            PopulateProjectSelector(saved.ProjectId);
        }

        HideBanner();
        if (await LoadBoardAsync(saved.ProjectId, saved.Id, token) && IsAlive)
        {
            ShowBanner($"\"{saved.Title}\" görevi oluşturuldu.", isError: false);
        }
    });

    private Task EditFocusedAsync() => RunExclusiveAsync(async token =>
    {
        if (FocusedCard is not { } card || _board is not { } board)
        {
            return;
        }

        var project = new ProjectOption(board.ProjectId, board.ProjectName);
        using var editor = WorkItemEditorForm.ForEdit(
            _operations, _session, card.Id, project, card.Title, card.Description, card.Priority, card.DueAtUtc, card.Status);
        if (editor.ShowDialog(FindForm()) != DialogResult.OK || editor.SavedWorkItem is null || !IsAlive)
        {
            return;
        }

        var saved = editor.SavedWorkItem;
        HideBanner();
        if (await LoadBoardAsync(board.ProjectId, saved.Id, token) && IsAlive)
        {
            ShowBanner($"\"{saved.Title}\" görevi güncellendi.", isError: false);
        }
    });

    /// <summary>Odaktaki kart için erişilebilir taşıma menüsü (sağ tık, Taşı düğmesi, Shift+F10).</summary>
    private void ShowMoveMenu(Control owner, Point location)
    {
        if (_isBusy || FocusedCard is not { } card)
        {
            return;
        }

        _menu?.Dispose();
        _menu = new ContextMenuStrip { Font = UiPalette.Body, ShowImageMargin = false };
        _menu.AccessibleName = $"\"{card.Title}\" görevi için işlemler";

        _menu.Items.Add(CreateMenuItem("Düzenle", "Enter", true, () => _ = EditFocusedAsync()));
        _menu.Items.Add(new ToolStripSeparator());
        foreach (var status in Statuses)
        {
            var target = status;
            _menu.Items.Add(CreateMenuItem(
                $"{status.ToTurkish()} sütununa taşı", null, status != card.Status, () => _ = MoveToColumnAsync(card, target)));
        }

        var count = ColumnCount(card.Status);
        var isFirst = card.IndexInColumn == 0;
        var isLast = card.IndexInColumn >= count - 1;
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(CreateMenuItem("Yukarı taşı", "Ctrl+↑", !isFirst, () => _ = MoveWithinColumnAsync(card, up: true)));
        _menu.Items.Add(CreateMenuItem("Aşağı taşı", "Ctrl+↓", !isLast, () => _ = MoveWithinColumnAsync(card, up: false)));
        _menu.Items.Add(CreateMenuItem("Sütunun başına taşı", null, !isFirst, () => _ = MoveToEdgeAsync(card, toStart: true)));
        _menu.Items.Add(CreateMenuItem("Sütunun sonuna taşı", null, !isLast, () => _ = MoveToEdgeAsync(card, toStart: false)));

        _menu.Show(owner, location);
    }

    private static ToolStripMenuItem CreateMenuItem(string text, string? shortcut, bool enabled, Action onClick)
    {
        var item = new ToolStripMenuItem(text) { Enabled = enabled, ShortcutKeyDisplayString = shortcut };
        item.Click += (_, _) => onClick();
        return item;
    }

    // ---------------------------------------------------------------- Durum yönetimi

    private void OnProjectChanged(object? sender, EventArgs e)
    {
        if (_suppressProjectChange || SelectedProjectId is not { } projectId)
        {
            return;
        }

        _ = RunExclusiveAsync(async token =>
        {
            HideBanner();
            await LoadBoardAsync(projectId, focusId: null, token);
        });
    }

    private void PopulateProjectSelector(Guid? selectId)
    {
        _suppressProjectChange = true;
        try
        {
            var items = _projectSelector.Properties.Items;
            items.BeginUpdate();
            try
            {
                items.Clear();
                foreach (var project in _projects)
                {
                    items.Add(project);
                }
            }
            finally
            {
                items.EndUpdate();
            }

            var index = selectId is null ? -1 : _projects.ToList().FindIndex(project => project.Id == selectId);
            _projectSelector.SelectedIndex = index >= 0 ? index : (_projects.Count > 0 ? 0 : -1);
        }
        finally
        {
            _suppressProjectChange = false;
        }
    }

    /// <summary>
    /// Ortak koruma: aynı anda tek işlem, işlem sürerken sürükleme/proje değiştirme/yenileme kapalı, ekran
    /// kapanınca iptal ve beklenmeyen hatalarda ham istisna yerine Türkçe mesaj.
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
            // Ekran kapatıldı; sonuç artık gösterilmez.
        }
        catch (Exception)
        {
            if (IsAlive)
            {
                ShowBanner(_board is null ? LoadErrorMessage : UnexpectedErrorMessage, isError: true);
            }
        }
        finally
        {
            if (IsAlive)
            {
                SetBusy(false);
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
        _tileView.OptionsDragDrop.AllowDrag = !isBusy;
        UseWaitCursor = isBusy;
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
        else if (!visible)
        {
            CloseOverlay();
        }

        _refreshButton.Text = visible ? "Yükleniyor…" : RefreshText;
    }

    private void CloseOverlay()
    {
        if (_overlay is not null)
        {
            SplashScreenManager.CloseOverlayForm(_overlay);
            _overlay = null;
        }
    }

    private void UpdateActionState()
    {
        var hasCard = FocusedCard is not null;
        _projectSelector.Enabled = !_isBusy && _projects.Count > 0;
        _refreshButton.Enabled = !_isBusy;
        _newButton.Enabled = !_isBusy;
        _editButton.Enabled = !_isBusy && hasCard;
        _moveButton.Enabled = !_isBusy && hasCard;
    }

    private void ShowEmptyState(bool noProjects)
    {
        _emptyState.Visible = noProjects;
        _boardCard.Visible = !noProjects;
    }

    private void ShowBanner(string message, bool isError)
    {
        _bannerText.Text = message;
        _bannerText.Appearance.ForeColor = isError ? UiPalette.Error : UiPalette.Navy;
        _banner.BackColor = isError ? UiPalette.ErrorBackground : UiPalette.InfoBackground;
        _banner.Visible = true;
    }

    private void HideBanner() => _banner.Visible = false;

    // ---------------------------------------------------------------- Yerleşim

    private static SimpleButton CreateToolbarButton(string text) => new()
    {
        Text = text,
        AutoSize = false,
        Size = new Size(110, 34),
        Anchor = AnchorStyles.Right,
        Margin = new Padding(0, 0, 8, 0)
    };

    private TableLayoutPanel CreateHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 2,
            Margin = new Padding(0, 0, 12, 14),
            BackColor = Color.Transparent
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var title = UiFactory.CreateText("Kanban Panosu", UiPalette.PageTitle, UiPalette.Navy, new Padding(0));
        var subtitle = UiFactory.CreateText(
            "Kartları sürükleyerek taşıyın. Klavye: Ctrl+←/→ sütun değiştirir, Ctrl+↑/↓ sırayı değiştirir, Shift+F10 menüyü açar.",
            UiPalette.Subtitle, UiPalette.Muted, new Padding(0, 2, 0, 0));

        header.Controls.Add(title, 0, 0);
        header.Controls.Add(subtitle, 0, 1);
        header.Controls.Add(_newButton, 1, 0);
        header.SetRowSpan(_newButton, 2);
        return header;
    }

    private TableLayoutPanel CreateToolbar()
    {
        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 6,
            RowCount = 1,
            Margin = new Padding(0, 0, 12, 12),
            BackColor = Color.Transparent
        };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var projectLabel = UiFactory.CreateFieldLabel("&Proje");
        projectLabel.Dock = DockStyle.None;
        projectLabel.AutoSizeMode = LabelAutoSizeMode.Default;
        projectLabel.Anchor = AnchorStyles.Left;
        projectLabel.Margin = new Padding(0, 0, 8, 0);

        toolbar.Controls.Add(projectLabel, 0, 0);
        toolbar.Controls.Add(_projectSelector, 1, 0);
        toolbar.Controls.Add(_refreshButton, 2, 0);
        toolbar.Controls.Add(new Panel { Width = 1, Height = 1, Margin = new Padding(0), BackColor = Color.Transparent }, 3, 0);
        toolbar.Controls.Add(_editButton, 4, 0);
        toolbar.Controls.Add(_moveButton, 5, 0);
        return toolbar;
    }

    private static CardPanel CreateEmptyState()
    {
        var card = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(32), AccentColor = UiPalette.Blue };
        var text = UiFactory.CreateText(NoProjectsMessage, UiPalette.SectionTitle, UiPalette.Navy, new Padding(0));
        text.Dock = DockStyle.Fill;
        text.AutoSizeMode = LabelAutoSizeMode.None;
        text.Appearance.TextOptions.HAlignment = HorzAlignment.Center;
        text.Appearance.TextOptions.VAlignment = VertAlignment.Center;
        text.Appearance.Options.UseTextOptions = true;
        card.Controls.Add(text);
        return card;
    }

    private (GridControl Grid, TileView View) CreateBoard()
    {
        var grid = new GridControl { Dock = DockStyle.Fill, AccessibleName = "Kanban panosu" };
        var view = new TileView(grid);
        grid.MainView = view;
        grid.ViewCollection.Add(view);

        // Kart alanları; kimlik alanlarının sütunu ve kart öğesi yoktur.
        var title = AddColumn(view, nameof(KanbanCardRow.Title));
        var description = AddColumn(view, nameof(KanbanCardRow.DescriptionPreview));
        var priority = AddColumn(view, nameof(KanbanCardRow.PriorityText));
        var due = AddColumn(view, nameof(KanbanCardRow.DueText));
        var status = AddColumn(view, nameof(KanbanCardRow.Status));
        var order = AddColumn(view, nameof(KanbanCardRow.IndexInColumn));

        view.ColumnSet.GroupColumn = status;
        // Sütun içi görünür sıra = panodaki sıra; TargetIndexInGroup bu sıraya göre hesaplanır.
        order.SortOrder = DevExpress.Data.ColumnSortOrder.Ascending;

        view.OptionsTiles.LayoutMode = TileViewLayoutMode.Kanban;
        view.OptionsTiles.ItemSize = new Size(270, 132);
        view.OptionsTiles.ItemPadding = new Padding(12, 10, 12, 10);
        view.OptionsTiles.ShowGroupText = true;
        view.OptionsTiles.ItemBorderVisibility = TileItemBorderVisibility.Always;
        view.OptionsBehavior.Editable = false;
        view.OptionsBehavior.AllowAddRows = DefaultBoolean.False;
        view.OptionsBehavior.AllowDeleteRows = DefaultBoolean.False;
        view.OptionsDragDrop.AllowDrag = true;
        view.OptionsDragDrop.ShowDropIndicators = true;
        view.OptionsKanban.ShowGroupBackground = DefaultBoolean.True;

        view.Appearance.GroupText.Font = UiPalette.SectionTitle;
        view.Appearance.GroupText.ForeColor = UiPalette.Navy;
        view.Appearance.GroupText.Options.UseFont = true;
        view.Appearance.GroupText.Options.UseForeColor = true;
        view.Appearance.ItemNormal.BackColor = UiPalette.Card;
        view.Appearance.ItemNormal.BorderColor = UiPalette.Border;
        view.Appearance.ItemNormal.Options.UseBackColor = true;
        view.Appearance.ItemNormal.Options.UseBorderColor = true;

        // Üç sabit sütun: boş olsalar da görünür ve bırakma hedefidir.
        foreach (var value in Statuses)
        {
            var group = new KanbanGroup { GroupValue = value, Caption = value.ToTurkish(), Name = $"kanban{value}" };
            view.OptionsKanban.Groups.Add(group);
            _groups[value] = group;
        }

        foreach (var group in _groups.Values)
        {
            foreach (var target in _groups.Values)
            {
                group.DropTargetGroups.Add(target);
            }
        }

        BuildTileTemplate(view, title, description, priority, due);

        view.BeforeItemDrag += OnBeforeItemDrag;
        view.BeforeItemDrop += OnBeforeItemDrop;
        view.ItemCustomize += OnItemCustomize;
        view.FocusedRowChanged += (_, _) => UpdateActionState();
        view.ItemDoubleClick += (_, e) =>
        {
            view.FocusedRowHandle = e.Item.RowHandle;
            _ = EditFocusedAsync();
        };
        view.ItemRightClick += (_, e) =>
        {
            view.FocusedRowHandle = e.Item.RowHandle;
            ShowMoveMenu(grid, grid.PointToClient(Cursor.Position));
        };

        return (grid, view);
    }

    /// <summary>Kart şablonu: başlık, kısa açıklama, altta öncelik rozeti ve teslim tarihi.</summary>
    private static void BuildTileTemplate(TileView view, GridColumn title, GridColumn description, GridColumn priority, GridColumn due)
    {
        view.TileColumns.Add(new TableColumnDefinition { Length = new TableDefinitionLength(78, TableDefinitionLengthType.Pixel) });
        view.TileColumns.Add(new TableColumnDefinition { Length = new TableDefinitionLength(1, TableDefinitionLengthType.Star) });
        view.TileRows.Add(new TableRowDefinition { Length = new TableDefinitionLength(42, TableDefinitionLengthType.Pixel) });
        view.TileRows.Add(new TableRowDefinition { Length = new TableDefinitionLength(1, TableDefinitionLengthType.Star) });
        view.TileRows.Add(new TableRowDefinition { Length = new TableDefinitionLength(24, TableDefinitionLengthType.Pixel) });
        view.TileSpans.Add(new TableSpan { RowIndex = 0, ColumnIndex = 0, ColumnSpan = 2 });
        view.TileSpans.Add(new TableSpan { RowIndex = 1, ColumnIndex = 0, ColumnSpan = 2 });

        AddElement(view, TitleElement, title, 0, 0, UiPalette.Label, UiPalette.Navy, TileItemContentAlignment.TopLeft, maxLines: 2);
        AddElement(view, DescriptionElement, description, 1, 0, UiPalette.Small, UiPalette.Muted, TileItemContentAlignment.TopLeft, maxLines: 2);
        AddElement(view, PriorityElement, priority, 2, 0, UiPalette.Badge, UiPalette.Muted, TileItemContentAlignment.MiddleCenter, maxLines: 1);
        AddElement(view, DueElement, due, 2, 1, UiPalette.Small, UiPalette.Muted, TileItemContentAlignment.MiddleRight, maxLines: 1);
    }

    private static void AddElement(
        TileView view, string name, GridColumn column, int row, int col, Font font, Color color,
        TileItemContentAlignment alignment, int maxLines)
    {
        var element = new TileViewItemElement
        {
            Name = name,
            Column = column,
            RowIndex = row,
            ColumnIndex = col,
            TextAlignment = alignment,
            MaxLineCount = maxLines
        };
        element.Appearance.Normal.Font = font;
        element.Appearance.Normal.ForeColor = color;
        element.Appearance.Normal.Options.UseFont = true;
        element.Appearance.Normal.Options.UseForeColor = true;
        view.TileTemplate.Add(element);
    }

    /// <summary>Kart başına renkler: öncelik rozeti, geciken görevde kırmızı kenarlık ve tarih, tamamlananda soluk başlık.</summary>
    private void OnItemCustomize(object? sender, TileViewItemCustomizeEventArgs e)
    {
        if (_tileView.GetRow(e.RowHandle) is not KanbanCardRow card)
        {
            return;
        }

        var (fore, back) = WorkItemBadges.Priority(card.Priority);
        if (FindElement(e.Item, PriorityElement) is { } priority)
        {
            priority.Appearance.Normal.ForeColor = fore;
            priority.Appearance.Normal.BackColor = back;
            priority.Appearance.Normal.Options.UseForeColor = true;
            priority.Appearance.Normal.Options.UseBackColor = true;
        }

        if (card.IsOverdue)
        {
            e.Item.AppearanceItem.Normal.BorderColor = UiPalette.Error;
            e.Item.AppearanceItem.Normal.Options.UseBorderColor = true;
            if (FindElement(e.Item, DueElement) is { } due)
            {
                due.Appearance.Normal.ForeColor = UiPalette.Error;
                due.Appearance.Normal.Font = UiPalette.Badge;
            }
        }
        else if (card.Status == WorkItemStatus.Done && FindElement(e.Item, TitleElement) is { } title)
        {
            title.Appearance.Normal.ForeColor = UiPalette.Muted;
        }
    }

    private static TileItemElement? FindElement(TileViewItem item, string name)
    {
        foreach (TileItemElement element in item.Elements)
        {
            if (element is TileViewItemElement { Name: var elementName } && elementName == name)
            {
                return element;
            }
        }

        return null;
    }

    private static GridColumn AddColumn(TileView view, string fieldName)
    {
        var column = view.Columns.AddField(fieldName);
        column.Visible = true;
        column.OptionsColumn.AllowEdit = false;
        return column;
    }

    // ---------------------------------------------------------------- Yaşam döngüsü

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
            _tileView.BeforeItemDrag -= OnBeforeItemDrag;
            _tileView.BeforeItemDrop -= OnBeforeItemDrop;
            _tileView.ItemCustomize -= OnItemCustomize;
            _projectSelector.SelectedIndexChanged -= OnProjectChanged;
            _menu?.Dispose();
            _menu = null;
            _lifetime.Dispose();
        }

        base.Dispose(disposing);
    }
}
