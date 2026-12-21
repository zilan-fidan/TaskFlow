using System.Globalization;
using DevExpress.Utils;
using DevExpress.XtraEditors;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Views.Grid;
using DevExpress.XtraSplashScreen;
using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Projects;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Desktop.Forms;
using TaskFlow.Desktop.Session;
using TaskFlow.Desktop.Ui;
using TaskFlow.Infrastructure.DependencyInjection;

namespace TaskFlow.Desktop.Views;

/// <summary>
/// Proje yönetim ekranı: listeleme, arama, oluşturma, düzenleme ve silme. Tüm servis çağrıları oturumdaki
/// kullanıcının kimliğiyle, her biri ayrı bir DI scope'unda ve arka planda yapılır (sahiplik kontrolü
/// IProjectService'tedir). Aynı anda tek işlem çalışır; ekran kapanınca bekleyen işlem iptal edilir.
/// Arama, yüklenmiş liste üzerinde yerel olarak yapılır.
/// </summary>
public sealed class ProjectsView : XtraUserControl
{
    private const string LoadErrorMessage = "Projeler yüklenemedi. Yenile düğmesiyle tekrar deneyebilirsiniz.";
    private const string UnexpectedErrorMessage = "Beklenmeyen bir hata oluştu. Lütfen tekrar deneyin.";
    private const string NoProjectsMessage = "Henüz bir projeniz yok. \"Yeni Proje\" ile ilk projenizi oluşturun.";
    private const string NoMatchMessage = "Aramanızla eşleşen proje bulunamadı.";
    private const string RefreshText = "Yeni&le";

    private readonly ScopedOperationRunner _operations;
    private readonly CurrentUserSession _session;
    private readonly CancellationTokenSource _lifetime = new();

    private readonly SimpleButton _newButton;
    private readonly SimpleButton _editButton;
    private readonly SimpleButton _deleteButton;
    private readonly SimpleButton _refreshButton;
    private readonly TextEdit _search;
    private readonly LabelControl _count;
    private readonly Panel _banner;
    private readonly LabelControl _bannerText;
    private readonly GridControl _grid;
    private readonly GridView _gridView;

    private IReadOnlyList<ProjectRow> _allRows = [];
    private bool _isBusy;
    private bool _hasLoaded;
    private IOverlaySplashScreenHandle? _overlay;

    public ProjectsView(ScopedOperationRunner operations, CurrentUserSession session)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _session = session ?? throw new ArgumentNullException(nameof(session));

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Appearance.BackColor = UiPalette.Surface;
        Appearance.Options.UseBackColor = true;

        _newButton = UiFactory.CreatePrimaryButton("&Yeni Proje");
        _newButton.Dock = DockStyle.None;
        _newButton.AutoSize = false;
        _newButton.Size = new Size(150, 40);
        _newButton.Anchor = AnchorStyles.Right;
        _newButton.Margin = new Padding(0);

        _editButton = CreateToolbarButton("&Düzenle");
        _deleteButton = CreateToolbarButton("&Sil");
        _refreshButton = CreateToolbarButton(RefreshText);
        _refreshButton.Margin = new Padding(0);

        _search = UiFactory.CreateTextEdit("Projelerde ara", "Proje adı veya açıklamada ara…");
        _search.Width = 320;
        _search.Anchor = AnchorStyles.Left;
        _search.Margin = new Padding(0, 0, 12, 0);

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

        (_grid, _gridView) = CreateGrid();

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
        root.Controls.Add(CreateGridCard(), 0, 3);
        Controls.Add(root);

        _newButton.Click += async (_, _) => await CreateProjectAsync();
        _editButton.Click += async (_, _) => await EditSelectedAsync();
        _deleteButton.Click += async (_, _) => await DeleteSelectedAsync();
        _refreshButton.Click += async (_, _) => await RefreshAsync();
        _search.EditValueChanged += (_, _) => ApplyFilter();
        _search.KeyDown += OnSearchKeyDown;

        UpdateActionState();
        ResumeLayout(false);
        PerformLayout();
    }

    private bool IsAlive => !IsDisposed && !Disposing && !_lifetime.IsCancellationRequested;

    private ProjectRow? SelectedRow => _gridView.GetFocusedRow() as ProjectRow;

    /// <summary>Listeyi yeniden yükler. Başka bir işlem sürerken yapılan çağrılar yok sayılır.</summary>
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
                _ = CreateProjectAsync();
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

    private Task CreateProjectAsync() => RunExclusiveAsync(async token =>
    {
        using var editor = ProjectEditorForm.ForCreate(_operations, _session);
        if (editor.ShowDialog(FindForm()) != DialogResult.OK || editor.SavedProject is null || !IsAlive)
        {
            return;
        }

        var saved = editor.SavedProject;
        // Yeni proje arama filtresi nedeniyle gizli kalmasın.
        _search.EditValue = null;
        await LoadAsync(saved.Id, token);
        if (IsAlive)
        {
            ShowBanner($"\"{saved.Name}\" projesi oluşturuldu.", isError: false);
        }
    });

    private Task EditSelectedAsync() => RunExclusiveAsync(async token =>
    {
        var row = SelectedRow;
        if (row is null)
        {
            return;
        }

        using var editor = ProjectEditorForm.ForEdit(_operations, _session, row.Id, row.Name, row.Description);
        if (editor.ShowDialog(FindForm()) != DialogResult.OK || editor.SavedProject is null || !IsAlive)
        {
            return;
        }

        var saved = editor.SavedProject;
        await LoadAsync(saved.Id, token);
        if (IsAlive)
        {
            ShowBanner($"\"{saved.Name}\" projesi güncellendi.", isError: false);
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
            $"\"{row.Name}\" projesini silmek istediğinize emin misiniz?" + Environment.NewLine + Environment.NewLine +
            "Bu projeye bağlı tüm görevler de kalıcı olarak silinecektir. Bu işlem geri alınamaz.";
        var answer = XtraMessageBox.Show(
            FindForm(),
            message,
            "Projeyi Sil",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes || !IsAlive)
        {
            return;
        }

        var ownerId = _session.RequireUser().Id;
        var projectId = row.Id;
        SetOverlay(true);
        var result = await _operations.RunInBackgroundAsync<IProjectService, ServiceResult>(
            (projects, ct) => projects.DeleteProjectAsync(ownerId, projectId, ct),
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
                ShowBanner($"\"{row.Name}\" projesi ve bağlı görevleri silindi.", isError: false);
            }

            return;
        }

        // Proje başka bir yerden silinmiş olabilir: listeyi güncelle, hatayı göster.
        if (result.Status == ServiceResultStatus.NotFound)
        {
            await LoadAsync(focusId: null, token);
        }

        if (IsAlive)
        {
            ShowBanner(result.ErrorMessage ?? "Proje silinemedi. Lütfen tekrar deneyin.", isError: true);
        }
    });

    /// <summary>
    /// Servisten listeyi alır ve tabloya bağlar; <paramref name="focusId"/> varsa o satırı seçer.
    /// Yalnızca <see cref="RunExclusiveAsync"/> içinden çağrılır.
    /// </summary>
    private async Task LoadAsync(Guid? focusId, CancellationToken token)
    {
        SetOverlay(true);
        var ownerId = _session.RequireUser().Id;
        var result = await _operations.RunInBackgroundAsync<IProjectService, ServiceResult<IReadOnlyList<ProjectDto>>>(
            (projects, ct) => projects.GetProjectsAsync(ownerId, ct),
            token);

        if (!IsAlive)
        {
            return;
        }

        if (!result.IsSuccess || result.Value is null)
        {
            // Önceki liste (varsa) ekranda kalır.
            ShowBanner(result.ErrorMessage ?? LoadErrorMessage, isError: true);
            return;
        }

        _allRows = result.Value.Select(ProjectRow.From).ToList();
        _hasLoaded = true;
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
    }

    private void ApplyFilter() => ApplyFilter(SelectedRow?.Id);

    private void ApplyFilter(Guid? focusId)
    {
        var term = (_search.Text ?? string.Empty).Trim();
        var compare = UiFormats.Culture.CompareInfo;
        var rows = term.Length == 0
            ? _allRows
            : _allRows
                .Where(row => compare.IndexOf(row.Name, term, CompareOptions.IgnoreCase) >= 0
                    || compare.IndexOf(row.Description ?? string.Empty, term, CompareOptions.IgnoreCase) >= 0)
                .ToList();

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
            : term.Length == 0
                ? $"{_allRows.Count} proje"
                : $"{rows.Count} / {_allRows.Count} proje";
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
            if (_gridView.GetRow(handle) is ProjectRow row && row.Id == id)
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

        var title = UiFactory.CreateText("Projeler", UiPalette.PageTitle, UiPalette.Navy, new Padding(0));
        var subtitle = UiFactory.CreateText(
            "Projelerinizi oluşturun, düzenleyin ve yönetin.", UiPalette.Subtitle, UiPalette.Muted, new Padding(0, 2, 0, 0));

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

    private CardPanel CreateGridCard()
    {
        var card = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(1) };
        card.Controls.Add(_grid);
        return card;
    }

    private (GridControl Grid, GridView View) CreateGrid()
    {
        var grid = new GridControl { Dock = DockStyle.Fill };
        var view = new GridView(grid);
        grid.MainView = view;
        grid.ViewCollection.Add(view);

        // Yalnızca aşağıda tanımlanan sütunlar gösterilir; proje kimliği tabloya eklenmez.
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
        view.RowHeight = 34;

        var name = AddColumn(view, nameof(ProjectRow.Name), "Proje adı", 220);
        name.AppearanceCell.Font = UiPalette.Label;
        name.AppearanceCell.ForeColor = UiPalette.Navy;
        name.AppearanceCell.Options.UseFont = true;
        name.AppearanceCell.Options.UseForeColor = true;
        var description = AddColumn(view, nameof(ProjectRow.DescriptionPreview), "Açıklama", 380);
        description.AppearanceCell.ForeColor = UiPalette.Muted;
        description.AppearanceCell.Options.UseForeColor = true;
        AddColumn(view, nameof(ProjectRow.CreatedAt), "Oluşturulma tarihi", 140, nameof(ProjectRow.CreatedAtUtc));
        AddColumn(view, nameof(ProjectRow.UpdatedAt), "Son güncellenme", 140, nameof(ProjectRow.UpdatedAtUtc));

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

        view.CustomDrawEmptyForeground += (_, e) =>
        {
            if (!_hasLoaded || view.RowCount > 0)
            {
                return;
            }

            var text = _allRows.Count == 0 ? NoProjectsMessage : NoMatchMessage;
            e.Appearance.Font = UiPalette.Body;
            e.Appearance.ForeColor = UiPalette.Muted;
            e.Appearance.TextOptions.HAlignment = HorzAlignment.Center;
            e.Appearance.TextOptions.VAlignment = VertAlignment.Center;
            e.Appearance.TextOptions.WordWrap = WordWrap.Wrap;
            e.Appearance.DrawString(e.Cache, text, e.Bounds);
            e.Handled = true;
        };

        return (grid, view);
    }

    private static DevExpress.XtraGrid.Columns.GridColumn AddColumn(
        GridView view, string fieldName, string caption, int width, string? sortFieldName = null)
    {
        var column = view.Columns.AddVisible(fieldName, caption);
        column.Width = width;
        column.OptionsColumn.AllowEdit = false;
        if (sortFieldName is not null)
        {
            // Metin tarih (dd.MM.yyyy) yanlış sıralanır; sıralama UTC değer üzerinden yapılır.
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
            _search.KeyDown -= OnSearchKeyDown;
            _lifetime.Dispose();
        }

        base.Dispose(disposing);
    }
}
