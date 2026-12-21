using System.Globalization;
using DevExpress.Utils;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Columns;
using DevExpress.XtraGrid.Views.Base;
using DevExpress.XtraGrid.Views.Grid;
using DevExpress.XtraSplashScreen;
using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Projects;
using TaskFlow.Application.DTOs.WorkItems;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Desktop.Forms;
using TaskFlow.Desktop.Session;
using TaskFlow.Desktop.Ui;
using TaskFlow.Domain.Enums;
using TaskFlow.Infrastructure.DependencyInjection;

namespace TaskFlow.Desktop.Views;

/// <summary>
/// Görev yönetim ekranı: kullanıcının tüm projelerindeki görevleri listeler, filtreler, oluşturur, düzenler ve
/// siler. Proje adları görev başına sorgu yapılmadan, projeler bir kez yüklenip bellekte eşleştirilerek
/// gösterilir. Her servis çağrısı oturumdaki kullanıcının kimliğiyle, ayrı bir DI scope'unda ve arka planda
/// yapılır; aynı anda tek işlem çalışır ve ekran kapanınca bekleyen işlem iptal edilir.
/// Filtreler (metin, proje, durum, öncelik) yüklenmiş liste üzerinde birlikte uygulanır.
/// </summary>
public sealed class WorkItemsView : XtraUserControl
{
    private const string LoadErrorMessage = "Görevler yüklenemedi. Yenile düğmesiyle tekrar deneyebilirsiniz.";
    private const string UnexpectedErrorMessage = "Beklenmeyen bir hata oluştu. Lütfen tekrar deneyin.";
    private const string NoProjectsMessage = "Görev eklemek için önce Projeler ekranından bir proje oluşturun.";
    private const string NoWorkItemsMessage = "Henüz göreviniz yok. \"Yeni Görev\" ile ilk görevinizi oluşturun.";
    private const string NoMatchMessage = "Seçili filtrelerle eşleşen görev bulunamadı.";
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
    private readonly CancellationTokenSource _lifetime = new();

    private readonly SimpleButton _newButton;
    private readonly SimpleButton _editButton;
    private readonly SimpleButton _deleteButton;
    private readonly SimpleButton _refreshButton;
    private readonly SimpleButton _clearFiltersButton;
    private readonly TextEdit _search;
    private readonly ComboBoxEdit _projectFilter;
    private readonly ComboBoxEdit _statusFilter;
    private readonly ComboBoxEdit _priorityFilter;
    private readonly LabelControl _count;
    private readonly Panel _banner;
    private readonly LabelControl _bannerText;
    private readonly GridControl _grid;
    private readonly GridView _gridView;
    private readonly GridColumn _statusColumn;
    private readonly GridColumn _priorityColumn;
    private readonly GridColumn _dueColumn;

    private IReadOnlyList<ProjectOption> _projects = [];
    private IReadOnlyList<WorkItemRow> _allRows = [];
    private bool _isBusy;
    private bool _hasLoaded;
    private bool _suppressFilterEvents;
    private IOverlaySplashScreenHandle? _overlay;

    public WorkItemsView(ScopedOperationRunner operations, CurrentUserSession session)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _session = session ?? throw new ArgumentNullException(nameof(session));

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

        _editButton = CreateToolbarButton("&Düzenle");
        _deleteButton = CreateToolbarButton("&Sil");
        _refreshButton = CreateToolbarButton(RefreshText);
        _refreshButton.Margin = new Padding(0);
        _clearFiltersButton = UiFactory.CreateLinkButton("&Filtreleri temizle");
        _clearFiltersButton.Anchor = AnchorStyles.Left;

        _search = UiFactory.CreateTextEdit("Görevlerde ara", "Başlık veya açıklamada ara…");
        _search.Width = 300;
        _search.Anchor = AnchorStyles.Left;
        _search.Margin = new Padding(0, 0, 12, 0);

        _projectFilter = CreateFilterCombo("Proje filtresi", 210);
        _statusFilter = CreateFilterCombo("Durum filtresi", 160);
        _priorityFilter = CreateFilterCombo("Öncelik filtresi", 160);
        _statusFilter.Properties.Items.Add(new FilterOption<WorkItemStatus?>("Tüm durumlar", null));
        foreach (var status in Enum.GetValues<WorkItemStatus>())
        {
            _statusFilter.Properties.Items.Add(new FilterOption<WorkItemStatus?>(status.ToTurkish(), status));
        }

        _priorityFilter.Properties.Items.Add(new FilterOption<WorkItemPriority?>("Tüm öncelikler", null));
        foreach (var priority in Enum.GetValues<WorkItemPriority>())
        {
            _priorityFilter.Properties.Items.Add(new FilterOption<WorkItemPriority?>(DisplayNames.Priority(priority), priority));
        }

        _statusFilter.SelectedIndex = 0;
        _priorityFilter.SelectedIndex = 0;
        PopulateProjectFilter();

        _count = UiFactory.CreateText(string.Empty, UiPalette.Small, UiPalette.Muted, new Padding(0, 0, 12, 0));
        _count.Dock = DockStyle.None;
        _count.AutoSizeMode = LabelAutoSizeMode.Default;
        _count.Anchor = AnchorStyles.Left;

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

        (_grid, _gridView, _statusColumn, _priorityColumn, _dueColumn) = CreateGrid();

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
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(CreateHeader(), 0, 0);
        root.Controls.Add(CreateToolbar(), 0, 1);
        root.Controls.Add(CreateFilterBar(), 0, 2);
        root.Controls.Add(_banner, 0, 3);
        root.Controls.Add(CreateGridCard(), 0, 4);
        Controls.Add(root);

        _newButton.Click += async (_, _) => await CreateWorkItemAsync();
        _editButton.Click += async (_, _) => await EditSelectedAsync();
        _deleteButton.Click += async (_, _) => await DeleteSelectedAsync();
        _refreshButton.Click += async (_, _) => await RefreshAsync();
        _clearFiltersButton.Click += (_, _) => ClearFilters();
        _search.EditValueChanged += OnFilterChanged;
        _search.KeyDown += OnSearchKeyDown;
        _projectFilter.SelectedIndexChanged += OnFilterChanged;
        _statusFilter.SelectedIndexChanged += OnFilterChanged;
        _priorityFilter.SelectedIndexChanged += OnFilterChanged;

        UpdateActionState();
        ResumeLayout(false);
        PerformLayout();
    }

    /// <summary>Filtre seçenekleri; metin listede gösterilir, değer null ise "tümü" anlamına gelir.</summary>
    private sealed record FilterOption<T>(string Text, T Value)
    {
        public override string ToString() => Text;
    }

    private bool IsAlive => !IsDisposed && !Disposing && !_lifetime.IsCancellationRequested;

    private WorkItemRow? SelectedRow => _gridView.GetFocusedRow() as WorkItemRow;

    private Guid? SelectedProjectFilter => (_projectFilter.SelectedItem as FilterOption<Guid?>)?.Value;

    private WorkItemStatus? SelectedStatusFilter => (_statusFilter.SelectedItem as FilterOption<WorkItemStatus?>)?.Value;

    private WorkItemPriority? SelectedPriorityFilter => (_priorityFilter.SelectedItem as FilterOption<WorkItemPriority?>)?.Value;

    private bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(_search.Text)
        || SelectedProjectFilter is not null
        || SelectedStatusFilter is not null
        || SelectedPriorityFilter is not null;

    /// <summary>Projeleri ve görevleri yeniden yükler. Başka bir işlem sürerken yapılan çağrılar yok sayılır.</summary>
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
        switch (keyData)
        {
            case Keys.Control | Keys.N:
                _ = CreateWorkItemAsync();
                return true;
            case Keys.F5:
                _ = RefreshAsync();
                return true;
            case Keys.Control | Keys.F:
                _search.Focus();
                _search.SelectAll();
                return true;
            default:
                return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    private Task CreateWorkItemAsync() => RunExclusiveAsync(async token =>
    {
        if (!_hasLoaded)
        {
            ShowBanner(LoadErrorMessage, isError: true);
            return;
        }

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

        using var editor = WorkItemEditorForm.ForCreate(_operations, _session, _projects, SelectedProjectFilter);
        if (editor.ShowDialog(FindForm()) != DialogResult.OK || editor.SavedWorkItem is null || !IsAlive)
        {
            return;
        }

        var saved = editor.SavedWorkItem;
        await LoadAsync(saved.Id, token);
        if (IsAlive)
        {
            EnsureVisible(saved.Id);
            ShowBanner($"\"{saved.Title}\" görevi oluşturuldu.", isError: false);
        }
    });

    private Task EditSelectedAsync() => RunExclusiveAsync(async token =>
    {
        var row = SelectedRow;
        if (row is null)
        {
            return;
        }

        var project = new ProjectOption(row.ProjectId, row.ProjectName);
        using var editor = WorkItemEditorForm.ForEdit(
            _operations, _session, row.Id, project, row.Title, row.Description, row.Priority, row.DueAtUtc, row.Status);
        if (editor.ShowDialog(FindForm()) != DialogResult.OK || editor.SavedWorkItem is null || !IsAlive)
        {
            return;
        }

        var saved = editor.SavedWorkItem;
        await LoadAsync(saved.Id, token);
        if (IsAlive)
        {
            EnsureVisible(saved.Id);
            ShowBanner($"\"{saved.Title}\" görevi güncellendi.", isError: false);
        }
    });

    private Task DeleteSelectedAsync() => RunExclusiveAsync(async token =>
    {
        var row = SelectedRow;
        if (row is null)
        {
            return;
        }

        var message =
            $"\"{row.Title}\" görevini silmek istediğinize emin misiniz?" + Environment.NewLine + Environment.NewLine +
            "Bu işlem geri alınamaz.";
        var answer = XtraMessageBox.Show(
            FindForm(),
            message,
            "Görevi Sil",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes || !IsAlive)
        {
            return;
        }

        var ownerId = _session.RequireUser().Id;
        var workItemId = row.Id;
        SetOverlay(true);
        var result = await _operations.RunInBackgroundAsync<IWorkItemService, ServiceResult>(
            (workItems, ct) => workItems.DeleteWorkItemAsync(ownerId, workItemId, ct),
            token);
        if (!IsAlive)
        {
            return;
        }

        if (result.IsSuccess)
        {
            await LoadAsync(focusId: null, token);
            if (IsAlive)
            {
                ShowBanner($"\"{row.Title}\" görevi silindi.", isError: false);
            }

            return;
        }

        // Görev başka bir yerden silinmiş olabilir: listeyi güncelle, hatayı göster.
        if (result.Status == ServiceResultStatus.NotFound)
        {
            await LoadAsync(focusId: null, token);
        }

        if (IsAlive)
        {
            ShowBanner(result.ErrorMessage ?? "Görev silinemedi. Lütfen tekrar deneyin.", isError: true);
        }
    });

    /// <summary>
    /// Önce projeleri, sonra tüm görevleri tek sorguyla alır (iki ayrı scope) ve proje adlarını bellekte eşleştirir.
    /// Hata olursa önceki liste (varsa) ekranda kalır. Yalnızca <see cref="RunExclusiveAsync"/> içinden çağrılır.
    /// </summary>
    private async Task LoadAsync(Guid? focusId, CancellationToken token)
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

        var workItemsResult = await _operations.RunInBackgroundAsync<IWorkItemService, ServiceResult<IReadOnlyList<WorkItemDto>>>(
            (workItems, ct) => workItems.GetAllWorkItemsAsync(ownerId, ct),
            token);
        if (!IsAlive)
        {
            return;
        }

        if (!workItemsResult.IsSuccess || workItemsResult.Value is null)
        {
            ShowBanner(workItemsResult.ErrorMessage ?? LoadErrorMessage, isError: true);
            return;
        }

        _projects = projectsResult.Value
            .Select(project => new ProjectOption(project.Id, project.Name))
            .OrderBy(project => project.Name, StringComparer.Create(UiFormats.Culture, ignoreCase: true))
            .ToList();
        var projectNames = _projects.ToDictionary(project => project.Id, project => project.Name);
        var nowUtc = DateTime.UtcNow;

        // Varsayılan düzen: açık görevler önce, teslim tarihi yakın olan önce (tarihsizler sonda); tamamlananlar en sonda.
        _allRows = workItemsResult.Value
            .Select(item => WorkItemRow.From(item, projectNames, nowUtc))
            .OrderBy(row => row.Status == WorkItemStatus.Done)
            .ThenBy(row => row.DueAtUtc is null)
            .ThenBy(row => row.DueAtUtc)
            .ThenByDescending(row => row.UpdatedAtUtc)
            .ToList();
        _hasLoaded = true;

        PopulateProjectFilter();
        ApplyFilter(focusId);
    }

    /// <summary>
    /// Ekrandaki tüm servis işlemleri için ortak koruma: aynı anda tek işlem (çift tıklama ve eşzamanlı
    /// istekler yok sayılır), işlem sürerken eylem düğmeleri devre dışı, ekran kapanınca iptal ve
    /// beklenmeyen hatalarda ham istisna yerine genel Türkçe mesaj.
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
                ShowBanner(_hasLoaded ? UnexpectedErrorMessage : LoadErrorMessage, isError: true);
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
        if (!isBusy)
        {
            SetOverlay(false);
        }

        UpdateActionState();
    }

    /// <summary>Servis çağrısı sürerken yükleniyor katmanı ve bekleme imleci gösterilir.</summary>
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

        UseWaitCursor = visible;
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
        var hasSelection = SelectedRow is not null;
        _newButton.Enabled = !_isBusy;
        _refreshButton.Enabled = !_isBusy;
        _editButton.Enabled = !_isBusy && hasSelection;
        _deleteButton.Enabled = !_isBusy && hasSelection;
        _clearFiltersButton.Enabled = HasActiveFilters;
    }

    /// <summary>Proje filtresini güncel projelerle doldurur; seçili proje hâlâ varsa seçimi korur.</summary>
    private void PopulateProjectFilter()
    {
        var selectedId = SelectedProjectFilter;
        _suppressFilterEvents = true;
        try
        {
            var items = _projectFilter.Properties.Items;
            items.BeginUpdate();
            try
            {
                items.Clear();
                items.Add(new FilterOption<Guid?>("Tüm projeler", null));
                foreach (var project in _projects)
                {
                    items.Add(new FilterOption<Guid?>(project.Name, project.Id));
                }
            }
            finally
            {
                items.EndUpdate();
            }

            var index = selectedId is null
                ? 0
                : Math.Max(0, _projects.ToList().FindIndex(project => project.Id == selectedId) + 1);
            _projectFilter.SelectedIndex = index;
        }
        finally
        {
            _suppressFilterEvents = false;
        }
    }

    private void OnFilterChanged(object? sender, EventArgs e)
    {
        if (!_suppressFilterEvents)
        {
            ApplyFilter(SelectedRow?.Id);
        }
    }

    private void ClearFilters()
    {
        _suppressFilterEvents = true;
        try
        {
            _search.EditValue = null;
            _projectFilter.SelectedIndex = 0;
            _statusFilter.SelectedIndex = 0;
            _priorityFilter.SelectedIndex = 0;
        }
        finally
        {
            _suppressFilterEvents = false;
        }

        ApplyFilter(SelectedRow?.Id);
    }

    /// <summary>Kaydedilen görev mevcut filtreler nedeniyle gizli kaldıysa filtreler temizlenir ve görev seçilir.</summary>
    private void EnsureVisible(Guid id)
    {
        if (SelectedRow?.Id == id || !_allRows.Any(row => row.Id == id))
        {
            return;
        }

        ClearFilters();
        FocusRow(id);
        UpdateActionState();
    }

    private void ApplyFilter(Guid? focusId)
    {
        var term = (_search.Text ?? string.Empty).Trim();
        var projectId = SelectedProjectFilter;
        var status = SelectedStatusFilter;
        var priority = SelectedPriorityFilter;
        var compare = UiFormats.Culture.CompareInfo;

        IEnumerable<WorkItemRow> query = _allRows;
        if (term.Length > 0)
        {
            query = query.Where(row => compare.IndexOf(row.Title, term, CompareOptions.IgnoreCase) >= 0
                || compare.IndexOf(row.Description ?? string.Empty, term, CompareOptions.IgnoreCase) >= 0);
        }

        if (projectId is not null)
        {
            query = query.Where(row => row.ProjectId == projectId);
        }

        if (status is not null)
        {
            query = query.Where(row => row.Status == status);
        }

        if (priority is not null)
        {
            query = query.Where(row => row.Priority == priority);
        }

        var rows = query.ToList();

        _gridView.BeginUpdate();
        try
        {
            _grid.DataSource = rows;
            FocusRow(focusId);
        }
        finally
        {
            _gridView.EndUpdate();
        }

        _count.Text = !_hasLoaded
            ? string.Empty
            : rows.Count == _allRows.Count
                ? $"{_allRows.Count} görev"
                : $"{rows.Count} / {_allRows.Count} görev";
        _gridView.Invalidate();
        UpdateActionState();
    }

    private void FocusRow(Guid? id)
    {
        if (id is null)
        {
            return;
        }

        for (var handle = 0; handle < _gridView.RowCount; handle++)
        {
            if (_gridView.GetRow(handle) is WorkItemRow row && row.Id == id)
            {
                _gridView.FocusedRowHandle = handle;
                _gridView.MakeRowVisible(handle);
                return;
            }
        }
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape && !string.IsNullOrEmpty(_search.Text))
        {
            _search.EditValue = null;
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.Down && _gridView.RowCount > 0)
        {
            _grid.Focus();
            e.Handled = true;
        }
    }

    private void ShowBanner(string message, bool isError)
    {
        _bannerText.Text = message;
        _bannerText.Appearance.ForeColor = isError ? UiPalette.Error : UiPalette.Navy;
        _banner.BackColor = isError ? UiPalette.ErrorBackground : UiPalette.InfoBackground;
        _banner.Visible = true;
    }

    private void HideBanner() => _banner.Visible = false;

    private static SimpleButton CreateToolbarButton(string text) => new()
    {
        Text = text,
        AutoSize = false,
        Size = new Size(110, 34),
        Anchor = AnchorStyles.Right,
        Margin = new Padding(0, 0, 8, 0)
    };

    private static ComboBoxEdit CreateFilterCombo(string accessibleName, int width)
    {
        var combo = new ComboBoxEdit
        {
            Width = width,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 12, 0),
            AccessibleName = accessibleName
        };
        combo.Properties.TextEditStyle = TextEditStyles.DisableTextEditor;
        combo.Properties.DropDownRows = 12;
        combo.Properties.Appearance.Font = UiPalette.Body;
        combo.Properties.Appearance.Options.UseFont = true;
        return combo;
    }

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

        var title = UiFactory.CreateText("Görevler", UiPalette.PageTitle, UiPalette.Navy, new Padding(0));
        var subtitle = UiFactory.CreateText(
            "Tüm projelerinizdeki görevleri tek yerden görüntüleyin ve yönetin.", UiPalette.Subtitle, UiPalette.Muted,
            new Padding(0, 2, 0, 0));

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
            Margin = new Padding(0, 0, 12, 10),
            BackColor = Color.Transparent
        };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        toolbar.Controls.Add(_search, 0, 0);
        toolbar.Controls.Add(_count, 1, 0);
        toolbar.Controls.Add(new Panel { Width = 1, Height = 1, Margin = new Padding(0), BackColor = Color.Transparent }, 2, 0);
        toolbar.Controls.Add(_editButton, 3, 0);
        toolbar.Controls.Add(_deleteButton, 4, 0);
        toolbar.Controls.Add(_refreshButton, 5, 0);
        return toolbar;
    }

    private FlowLayoutPanel CreateFilterBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0, 0, 12, 12),
            BackColor = Color.Transparent
        };
        bar.Controls.Add(_projectFilter);
        bar.Controls.Add(_statusFilter);
        bar.Controls.Add(_priorityFilter);
        _clearFiltersButton.Margin = new Padding(0, 4, 0, 0);
        bar.Controls.Add(_clearFiltersButton);
        return bar;
    }

    private CardPanel CreateGridCard()
    {
        var card = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(1) };
        card.Controls.Add(_grid);
        return card;
    }

    private (GridControl Grid, GridView View, GridColumn Status, GridColumn Priority, GridColumn Due) CreateGrid()
    {
        var grid = new GridControl { Dock = DockStyle.Fill };
        var view = new GridView(grid);
        grid.MainView = view;
        grid.ViewCollection.Add(view);

        // Yalnızca aşağıda tanımlanan sütunlar gösterilir; görev ve proje kimlikleri tabloya eklenmez.
        view.OptionsBehavior.AutoPopulateColumns = false;
        view.OptionsBehavior.Editable = false;
        view.OptionsBehavior.ReadOnly = true;
        view.OptionsView.ShowGroupPanel = false;
        view.OptionsView.ShowIndicator = false;
        view.OptionsView.ColumnAutoWidth = true;
        view.OptionsView.ShowVerticalLines = DefaultBoolean.False;
        view.OptionsCustomization.AllowGroup = false;
        view.OptionsCustomization.AllowFilter = false;
        view.OptionsCustomization.AllowSort = true;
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

        var title = AddColumn(view, nameof(WorkItemRow.Title), "Görev başlığı", 260);
        title.AppearanceCell.Font = UiPalette.Label;
        title.AppearanceCell.ForeColor = UiPalette.Navy;
        title.AppearanceCell.Options.UseFont = true;
        title.AppearanceCell.Options.UseForeColor = true;
        AddColumn(view, nameof(WorkItemRow.ProjectName), "Proje", 150);
        var status = AddColumn(view, nameof(WorkItemRow.StatusText), "Durum", 120, nameof(WorkItemRow.Status));
        var priority = AddColumn(view, nameof(WorkItemRow.PriorityText), "Öncelik", 95, nameof(WorkItemRow.Priority));
        var due = AddColumn(view, nameof(WorkItemRow.DueAt), "Teslim tarihi", 130, nameof(WorkItemRow.DueAtUtc));
        AddColumn(view, nameof(WorkItemRow.UpdatedAt), "Son güncellenme", 130, nameof(WorkItemRow.UpdatedAtUtc));

        view.FocusedRowChanged += (_, _) => UpdateActionState();
        view.DoubleClick += async (_, _) =>
        {
            var hit = view.CalcHitInfo(grid.PointToClient(MousePosition));
            if (hit.InRow)
            {
                await EditSelectedAsync();
            }
        };
        view.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && e.Modifiers == Keys.None)
            {
                e.Handled = true;
                await EditSelectedAsync();
            }
            else if (e.KeyCode == Keys.Delete && e.Modifiers == Keys.None)
            {
                e.Handled = true;
                await DeleteSelectedAsync();
            }
        };
        view.RowCellStyle += (_, e) => StyleDueCell(view, e);
        view.CustomDrawCell += (_, e) => DrawBadge(view, e);
        view.CustomDrawEmptyForeground += (_, e) =>
        {
            if (!_hasLoaded || view.RowCount > 0)
            {
                return;
            }

            var text = _projects.Count == 0 ? NoProjectsMessage
                : _allRows.Count == 0 ? NoWorkItemsMessage
                : NoMatchMessage;
            e.Appearance.Font = UiPalette.Body;
            e.Appearance.ForeColor = UiPalette.Muted;
            e.Appearance.TextOptions.HAlignment = HorzAlignment.Center;
            e.Appearance.TextOptions.VAlignment = VertAlignment.Center;
            e.Appearance.TextOptions.WordWrap = WordWrap.Wrap;
            e.Appearance.DrawString(e.Cache, text, e.Bounds);
            e.Handled = true;
        };

        return (grid, view, status, priority, due);
    }

    /// <summary>Geciken görevlerin teslim tarihi kırmızı ve kalın, tarihsiz görevlerin soluk gösterilir.</summary>
    private void StyleDueCell(GridView view, RowCellStyleEventArgs e)
    {
        if (e.Column != _dueColumn || view.GetRow(e.RowHandle) is not WorkItemRow row)
        {
            return;
        }

        if (row.IsOverdue)
        {
            e.Appearance.ForeColor = UiPalette.Error;
            e.Appearance.Font = UiPalette.Label;
        }
        else if (row.DueAtUtc is null)
        {
            e.Appearance.ForeColor = UiPalette.Muted;
        }
    }

    /// <summary>Durum ve öncelik hücrelerini renkli rozet olarak çizer; seçili satır zemini korunur.</summary>
    private void DrawBadge(GridView view, RowCellCustomDrawEventArgs e)
    {
        if ((e.Column != _statusColumn && e.Column != _priorityColumn) || view.GetRow(e.RowHandle) is not WorkItemRow row)
        {
            return;
        }

        var (fore, back) = e.Column == _statusColumn
            ? WorkItemBadges.Status(row.Status)
            : WorkItemBadges.Priority(row.Priority);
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

    private static GridColumn AddColumn(
        GridView view, string fieldName, string caption, int width, string? sortFieldName = null)
    {
        var column = view.Columns.AddVisible(fieldName, caption);
        column.Width = width;
        column.OptionsColumn.AllowEdit = false;
        if (sortFieldName is not null)
        {
            // Gösterilen metin yerine alttaki değerle sıralanır (tarih, durum ve öncelik sırası).
            column.FieldNameSortGroup = sortFieldName;
        }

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
            CloseOverlay();
            _search.EditValueChanged -= OnFilterChanged;
            _search.KeyDown -= OnSearchKeyDown;
            _projectFilter.SelectedIndexChanged -= OnFilterChanged;
            _statusFilter.SelectedIndexChanged -= OnFilterChanged;
            _priorityFilter.SelectedIndexChanged -= OnFilterChanged;
            _lifetime.Dispose();
        }

        base.Dispose(disposing);
    }
}
