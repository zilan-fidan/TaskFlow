using DevExpress.Utils;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;
using DevExpress.XtraEditors.Repository;
using DevExpress.XtraGrid;
using DevExpress.XtraGrid.Columns;
using DevExpress.XtraGrid.Views.Base;
using DevExpress.XtraGrid.Views.Grid;
using DevExpress.XtraSplashScreen;
using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.AI;
using TaskFlow.Application.DTOs.Projects;
using TaskFlow.Application.DTOs.WorkItems;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Desktop.Session;
using TaskFlow.Desktop.Ui;
using TaskFlow.Infrastructure.AI;
using TaskFlow.Infrastructure.DependencyInjection;

namespace TaskFlow.Desktop.Views;

/// <summary>
/// AI Asistanı: seçilen proje ve kullanıcının yazdığı hedef için mevcut <see cref="IAiTaskSuggestionService"/>
/// üzerinden Gemini görev önerileri alır; kullanıcı seçtiği önerileri onaylayarak gerçek göreve dönüştürür.
/// <list type="bullet">
/// <item>Her istekten önce Gemini'ye gidecek bilgiler (proje adı, açıklaması, hedef metni) gösterilir ve onay
/// alınır; onaysız API çağrısı yapılmaz. Kullanıcı bilgileri ve diğer projeler servise hiç verilmez.</item>
/// <item>Aynı anda tek işlem yürür; öneri isteği ve toplu ekleme İptal ile durdurulabilir. Proje değişince
/// bekleyen istek iptal edilir, öneriler temizlenir ve geç gelen eski sonuç sürüm kontrolüyle yok sayılır.</item>
/// <item>Öneriler otomatik kaydedilmez. Seçilenler onaydan sonra <see cref="IWorkItemService.CreateWorkItemAsync"/>
/// ile her biri ayrı DI scope'unda kaydedilir; eklenen öneri kilitlenir, başarısızlar tekrar denenebilir.</item>
/// </list>
/// </summary>
public sealed class AiAssistantView : XtraUserControl
{
    private const string UnexpectedErrorMessage = "Beklenmeyen bir hata oluştu. Lütfen tekrar deneyin.";
    private const string LoadErrorMessage = "Projeler yüklenemedi. Yenile düğmesiyle tekrar deneyebilirsiniz.";
    private const string NoSuggestionsMessage =
        "Henüz öneri yok. Bir proje seçip hedefinizi yazın, ardından \"Öneri Oluştur\" düğmesine basın.";
    private const string GeneratingMessage = "Öneriler hazırlanıyor… İsterseniz İptal ile durdurabilirsiniz.";
    private const string NotConfiguredNotice =
        "API anahtarı tanımlanmamış. Yapay zekâ önerileri için GEMINI_API_KEY ortam değişkenini tanımlayıp uygulamayı " +
        "yeniden başlatın. Diğer ekranlar bu durumdan etkilenmez.";
    private const string PrivacyNotice =
        "\"Öneri Oluştur\" ile seçili projenin adı, açıklaması ve yazdığınız hedef metni Google Gemini hizmetine " +
        "gönderilir. Kullanıcı bilgileriniz, e-posta adresiniz, parolanız ve diğer projeleriniz gönderilmez. " +
        "Her istekten önce onayınız alınır.";
    private const int MaxConsentPreviewLength = 300;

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

    private readonly ComboBoxEdit _projectSelector;
    private readonly SimpleButton _refreshButton;
    private readonly MemoEdit _goal;
    private readonly LabelControl _goalCounter;
    private readonly SpinEdit _count;
    private readonly LabelControl _privacyNotice;
    private readonly LabelControl _configNotice;
    private readonly SimpleButton _generateButton;
    private readonly SimpleButton _cancelButton;
    private readonly SimpleButton _selectAllButton;
    private readonly SimpleButton _clearSelectionButton;
    private readonly SimpleButton _addButton;
    private readonly LabelControl _suggestionCount;
    private readonly LabelControl _progressText;
    private readonly MarqueeProgressBarControl _progress;
    private readonly Panel _banner;
    private readonly LabelControl _bannerText;
    private readonly TableLayoutPanel _body;
    private readonly CardPanel _noProjectsCard;
    private readonly GridControl _grid;
    private readonly GridView _gridView;
    private readonly GridColumn _selectedColumn;
    private readonly GridColumn _priorityColumn;
    private readonly GridColumn _stateColumn;

    private IReadOnlyList<AiProjectOption> _projects = [];
    private List<AiSuggestionRow> _rows = [];
    private Guid? _suggestionsProjectId;
    private Activity _activity;
    private CancellationTokenSource? _requestCts;
    private int _requestVersion;
    private bool? _aiConfigured;
    private bool _hasLoaded;
    private bool _suppressProjectEvents;
    private IOverlaySplashScreenHandle? _overlay;

    public AiAssistantView(ScopedOperationRunner operations, CurrentUserSession session)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _session = session ?? throw new ArgumentNullException(nameof(session));

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Appearance.BackColor = UiPalette.Surface;
        Appearance.Options.UseBackColor = true;

        _projectSelector = new ComboBoxEdit
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 8, 0),
            AccessibleName = "Proje seçimi"
        };
        _projectSelector.Properties.TextEditStyle = TextEditStyles.DisableTextEditor;
        _projectSelector.Properties.DropDownRows = 12;
        _projectSelector.Properties.NullValuePrompt = "Proje seçin";
        _projectSelector.Properties.Appearance.Font = UiPalette.Body;
        _projectSelector.Properties.Appearance.Options.UseFont = true;

        _refreshButton = new SimpleButton
        {
            Text = "Yeni&le",
            AutoSize = false,
            Size = new Size(84, 30),
            Margin = new Padding(0),
            Anchor = AnchorStyles.Right
        };

        _goal = new MemoEdit
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Width = 340,
            Height = 150,
            Margin = new Padding(0),
            AccessibleName = "Proje hedefi"
        };
        _goal.Properties.MaxLength = GenerateTaskSuggestionsRequest.MaxGoalLength;
        _goal.Properties.ScrollBars = ScrollBars.Vertical;
        _goal.Properties.WordWrap = true;
        _goal.Properties.NullValuePrompt = "Örn: Mobil uygulamanın ilk sürümünü iki hafta içinde test edilebilir hâle getirmek istiyorum.";
        _goal.Properties.Appearance.Font = UiPalette.Body;
        _goal.Properties.Appearance.Options.UseFont = true;

        _goalCounter = UiFactory.CreateText(string.Empty, UiPalette.Small, UiPalette.Muted, new Padding(0, 4, 0, 0));
        _goalCounter.Appearance.TextOptions.HAlignment = HorzAlignment.Far;
        _goalCounter.Appearance.Options.UseTextOptions = true;

        _count = new SpinEdit
        {
            Width = 90,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0),
            AccessibleName = "Öneri sayısı"
        };
        _count.Properties.IsFloatValue = false;
        _count.Properties.MinValue = GenerateTaskSuggestionsRequest.MinCount;
        _count.Properties.MaxValue = GenerateTaskSuggestionsRequest.MaxCount;
        _count.Properties.Appearance.Font = UiPalette.Body;
        _count.Properties.Appearance.Options.UseFont = true;
        _count.Value = GenerateTaskSuggestionsRequest.DefaultCount;

        _privacyNotice = CreateNotice(PrivacyNotice, UiPalette.Navy, UiPalette.InfoBackground);
        _configNotice = CreateNotice(NotConfiguredNotice, UiPalette.Warning, UiPalette.WarningBackground);
        _configNotice.Visible = false;

        _generateButton = UiFactory.CreatePrimaryButton("Öneri &Oluştur");
        _generateButton.Margin = new Padding(0, 0, 8, 0);
        _cancelButton = new SimpleButton
        {
            Text = "İpt&al",
            Dock = DockStyle.Fill,
            Height = 42,
            Margin = new Padding(0)
        };

        _selectAllButton = CreateToolbarButton("&Tümünü Seç", 110);
        _clearSelectionButton = CreateToolbarButton("Seçimi Te&mizle", 130);
        _addButton = UiFactory.CreatePrimaryButton("Seçilen Görevleri &Ekle");
        _addButton.Dock = DockStyle.None;
        _addButton.AutoSize = false;
        _addButton.Size = new Size(210, 36);
        _addButton.Anchor = AnchorStyles.Right;
        _addButton.Margin = new Padding(0);

        _suggestionCount = UiFactory.CreateText(string.Empty, UiPalette.Small, UiPalette.Muted, new Padding(10, 0, 12, 0));
        _suggestionCount.Dock = DockStyle.None;
        _suggestionCount.AutoSizeMode = LabelAutoSizeMode.Default;
        _suggestionCount.Anchor = AnchorStyles.Left;

        _progress = new MarqueeProgressBarControl
        {
            Dock = DockStyle.Fill,
            Height = 6,
            Margin = new Padding(0, 0, 0, 4),
            Visible = false
        };
        _progressText = UiFactory.CreateText(string.Empty, UiPalette.Small, UiPalette.Blue, new Padding(0, 0, 0, 8));
        _progressText.Visible = false;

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

        (_grid, _gridView, _selectedColumn, _priorityColumn, _stateColumn) = CreateGrid();

        _noProjectsCard = new CardPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(22, 20, 22, 20), Visible = false };
        _noProjectsCard.AccentColor = UiPalette.Blue;
        var noProjectsLayout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, BackColor = Color.Transparent };
        noProjectsLayout.Controls.Add(UiFactory.CreateText("Henüz projeniz yok", UiPalette.SectionTitle, UiPalette.Navy, new Padding(0, 0, 0, 4)), 0, 0);
        noProjectsLayout.Controls.Add(UiFactory.CreateText(
            "AI Asistanı önerileri bir projeye göre hazırlar. Önce Projeler ekranından bir proje oluşturun, sonra bu ekrana dönün.",
            UiPalette.Body, UiPalette.Muted, new Padding(0)), 0, 1);
        _noProjectsCard.Controls.Add(noProjectsLayout);

        _body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.Transparent
        };
        _body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 400));
        _body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _body.Controls.Add(CreateRequestCard(), 0, 0);
        _body.Controls.Add(CreateSuggestionsCard(), 1, 0);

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
        root.Controls.Add(_banner, 0, 1);
        root.Controls.Add(_noProjectsCard, 0, 2);
        root.Controls.Add(_body, 0, 3);
        Controls.Add(root);

        _projectSelector.SelectedIndexChanged += OnProjectChanged;
        _goal.EditValueChanged += OnGoalChanged;
        _refreshButton.Click += async (_, _) => await LoadProjectsAsync();
        _generateButton.Click += async (_, _) => await GenerateAsync();
        _cancelButton.Click += (_, _) => CancelRequest();
        _selectAllButton.Click += (_, _) => SetAllSelected(true);
        _clearSelectionButton.Click += (_, _) => SetAllSelected(false);
        _addButton.Click += async (_, _) => await AddSelectedAsync();

        UpdateGoalCounter();
        UpdateState();
        ResumeLayout(false);
        PerformLayout();
    }

    private enum Activity
    {
        None,
        LoadingProjects,
        Preparing,
        Generating,
        Importing
    }

    private bool IsAlive => !IsDisposed && !Disposing && !_lifetime.IsCancellationRequested;

    private AiProjectOption? SelectedProject => _projectSelector.SelectedItem as AiProjectOption;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (!DesignMode)
        {
            _ = LoadProjectsAsync();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.F5 when _activity == Activity.None:
                _ = LoadProjectsAsync();
                return true;
            case Keys.Escape when _activity is Activity.Generating or Activity.Importing:
                CancelRequest();
                return true;
            default:
                return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    /// <summary>
    /// Kullanıcının projelerini ve yapay zekâ yapılandırmasını (yalnızca anahtarın tanımlı olup olmadığı) yükler.
    /// Seçili proje listede kalıyorsa korunur; kalmıyorsa öneriler temizlenir.
    /// </summary>
    private async Task LoadProjectsAsync()
    {
        if (_activity != Activity.None || !IsAlive)
        {
            return;
        }

        SetActivity(Activity.LoadingProjects);
        SetOverlay(true);
        try
        {
            HideBanner();
            var token = _lifetime.Token;
            var ownerId = _session.RequireUser().Id;
            _aiConfigured ??= await _operations.RunInBackgroundAsync<GeminiOptions, bool>(
                (options, _) => Task.FromResult(options.IsConfigured), token);
            var result = await _operations.RunInBackgroundAsync<IProjectService, ServiceResult<IReadOnlyList<ProjectDto>>>(
                (projects, ct) => projects.GetProjectsAsync(ownerId, ct), token);
            if (!IsAlive)
            {
                return;
            }

            if (!result.IsSuccess || result.Value is null)
            {
                ShowBanner(result.ErrorMessage ?? LoadErrorMessage, BannerKind.Error);
                return;
            }

            _hasLoaded = true;
            BindProjects(result.Value.Select(project => new AiProjectOption(project.Id, project.Name, project.Description)).ToList());
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            if (IsAlive)
            {
                ShowBanner(LoadErrorMessage, BannerKind.Error);
            }
        }
        finally
        {
            if (IsAlive)
            {
                SetOverlay(false);
                SetActivity(Activity.None);
            }
        }
    }

    private void BindProjects(IReadOnlyList<AiProjectOption> projects)
    {
        var previousId = SelectedProject?.Id;
        _projects = projects;

        _suppressProjectEvents = true;
        try
        {
            _projectSelector.Properties.Items.BeginUpdate();
            _projectSelector.Properties.Items.Clear();
            _projectSelector.Properties.Items.AddRange(projects.ToArray());
            _projectSelector.Properties.Items.EndUpdate();
            _projectSelector.SelectedItem = projects.FirstOrDefault(project => project.Id == previousId) ?? projects.FirstOrDefault();
        }
        finally
        {
            _suppressProjectEvents = false;
        }

        if (SelectedProject?.Id != _suggestionsProjectId)
        {
            ClearSuggestions();
        }

        _noProjectsCard.Visible = projects.Count == 0;
        _body.Visible = projects.Count > 0;
    }

    /// <summary>
    /// Proje değişince önceki öneriler temizlenir. Öneri isteği sürüyorsa iptal edilir ve sürüm artırılır; geç
    /// gelen sonuç yeni projede gösterilmez. İşlem, iptal edilen istek gerçekten bitene kadar meşgul kalır.
    /// </summary>
    private void OnProjectChanged(object? sender, EventArgs e)
    {
        if (_suppressProjectEvents)
        {
            return;
        }

        if (_activity == Activity.Generating)
        {
            _requestVersion++;
            _requestCts?.Cancel();
        }

        HideBanner();
        ClearSuggestions();
        UpdateState();
    }

    private async Task GenerateAsync()
    {
        if (_activity != Activity.None || !IsAlive || SelectedProject is not { } selected)
        {
            return;
        }

        var goal = _goal.Text.Trim();
        if (goal.Length == 0)
        {
            ShowBanner("Önerilerin hazırlanabilmesi için proje hedefini yazın.", BannerKind.Error);
            _goal.Focus();
            return;
        }

        if (goal.Length > GenerateTaskSuggestionsRequest.MaxGoalLength)
        {
            ShowBanner($"Hedef metni en fazla {GenerateTaskSuggestionsRequest.MaxGoalLength} karakter olabilir.", BannerKind.Error);
            _goal.Focus();
            return;
        }

        if (_aiConfigured == false)
        {
            ShowBanner(NotConfiguredNotice, BannerKind.Error);
            return;
        }

        var count = Math.Clamp((int)_count.Value, GenerateTaskSuggestionsRequest.MinCount, GenerateTaskSuggestionsRequest.MaxCount);
        var ownerId = _session.RequireUser().Id;
        HideBanner();

        // Onay penceresinde gösterilenle servisin göndereceği birebir aynı olsun diye proje güncel hâliyle okunur.
        SetActivity(Activity.Preparing);
        ProjectDto project;
        try
        {
            var projectResult = await _operations.RunInBackgroundAsync<IProjectService, ServiceResult<ProjectDto>>(
                (projects, ct) => projects.GetProjectAsync(ownerId, selected.Id, ct), _lifetime.Token);
            if (!IsAlive)
            {
                return;
            }

            if (!projectResult.IsSuccess || projectResult.Value is null)
            {
                SetActivity(Activity.None);
                await LoadProjectsAsync();
                if (IsAlive)
                {
                    ShowBanner("Seçilen proje bulunamadı. Proje silinmiş olabilir; proje listesi yenilendi.", BannerKind.Error);
                }

                return;
            }

            project = projectResult.Value;
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            if (IsAlive)
            {
                SetActivity(Activity.None);
                ShowBanner(UnexpectedErrorMessage, BannerKind.Error);
            }

            return;
        }

        if (!ConfirmDataSharing(project, goal))
        {
            SetActivity(Activity.None);
            ShowBanner("İstek gönderilmedi. Gemini hizmetine hiçbir bilgi iletilmedi.", BannerKind.Info);
            return;
        }

        if (!IsAlive || SelectedProject?.Id != project.Id)
        {
            if (IsAlive)
            {
                SetActivity(Activity.None);
            }

            return;
        }

        var version = ++_requestVersion;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _requestCts = request;
        ClearSuggestions();
        SetActivity(Activity.Generating);
        try
        {
            var projectId = project.Id;
            var result = await _operations.RunInBackgroundAsync<IAiTaskSuggestionService, TaskSuggestionResult>(
                (service, ct) => service.GenerateSuggestionsAsync(ownerId, new GenerateTaskSuggestionsRequest(projectId, goal, count), ct),
                request.Token);
            if (!IsAlive || version != _requestVersion || SelectedProject?.Id != projectId)
            {
                return; // eski isteğin sonucu: yeni projeye uygulanmaz
            }

            if (result.IsSuccess)
            {
                _rows = result.Suggestions.Select(AiSuggestionRow.From).ToList();
                _suggestionsProjectId = projectId;
                BindRows();
                ShowBanner(
                    $"{_rows.Count} öneri hazır. Eklemek istemediklerinizin seçimini kaldırıp \"Seçilen Görevleri Ekle\" düğmesine basın.",
                    BannerKind.Info);
            }
            else
            {
                if (result.Status == TaskSuggestionStatus.NotConfigured)
                {
                    _aiConfigured = false;
                }

                ShowBanner(FailureMessage(result), BannerKind.Error);
            }
        }
        catch (OperationCanceledException)
        {
            if (IsAlive && version == _requestVersion)
            {
                ShowBanner("Öneri isteği iptal edildi.", BannerKind.Info);
            }
        }
        catch (Exception)
        {
            if (IsAlive && version == _requestVersion)
            {
                ShowBanner("Yapay zekâ önerileri alınamadı. Lütfen tekrar deneyin.", BannerKind.Error);
            }
        }
        finally
        {
            _requestCts = null;
            if (IsAlive)
            {
                SetActivity(Activity.None);
            }
        }
    }

    /// <summary>Gemini'ye gönderilecek bilgileri açıkça listeler; yalnızca "Evet" ile istek gönderilir.</summary>
    private bool ConfirmDataSharing(ProjectDto project, string goal)
    {
        var description = string.IsNullOrWhiteSpace(project.Description) ? "(açıklama yok)" : Preview(project.Description.Trim());
        var message =
            "Görev önerileri için aşağıdaki bilgiler Google Gemini hizmetine gönderilecek:" + Environment.NewLine + Environment.NewLine +
            $"• Proje adı: {project.Name}" + Environment.NewLine +
            $"• Proje açıklaması: {description}" + Environment.NewLine +
            $"• Hedef metni ({goal.Length} karakter): {Preview(goal)}" + Environment.NewLine + Environment.NewLine +
            "Kullanıcı bilgileriniz, e-posta adresiniz, parolanız ve diğer projelerinizin bilgileri gönderilmez." +
            Environment.NewLine + Environment.NewLine +
            "Bu bilgilerin gönderilmesini onaylıyor musunuz?";

        return XtraMessageBox.Show(
            FindForm(),
            message,
            "Gemini'ye Gönderilecek Bilgiler",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    private static string Preview(string text)
    {
        var singleLine = string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return singleLine.Length <= MaxConsentPreviewLength ? singleLine : string.Concat(singleLine.AsSpan(0, MaxConsentPreviewLength), "…");
    }

    /// <summary>Servis durumuna göre Türkçe mesaj; API anahtarı, ham yanıt veya istisna ayrıntısı içermez.</summary>
    private static string FailureMessage(TaskSuggestionResult result) => result.Status switch
    {
        TaskSuggestionStatus.NotConfigured => NotConfiguredNotice,
        TaskSuggestionStatus.AuthenticationFailed =>
            "Kimlik doğrulama başarısız: Gemini hizmeti API anahtarını kabul etmedi. GEMINI_API_KEY değerinin geçerli olduğunu kontrol edin.",
        TaskSuggestionStatus.QuotaExceeded =>
            "Gemini kota veya istek sınırı aşıldı. Bir süre bekleyip tekrar deneyin.",
        TaskSuggestionStatus.Timeout =>
            "Gemini hizmeti zamanında yanıt vermedi (zaman aşımı). Lütfen tekrar deneyin.",
        TaskSuggestionStatus.NetworkError =>
            "Gemini hizmetine bağlanılamadı. İnternet bağlantınızı kontrol edip tekrar deneyin.",
        TaskSuggestionStatus.ServiceUnavailable =>
            "Gemini hizmeti şu anda kullanılamıyor. Lütfen daha sonra tekrar deneyin.",
        TaskSuggestionStatus.RequestRejected =>
            "Gemini hizmeti isteği reddetti. Model ayarını (TASKFLOW_GEMINI_MODEL) kontrol edin.",
        TaskSuggestionStatus.InvalidResponse =>
            "Gemini hizmetinden geçerli öneri alınamadı (geçersiz yanıt). Lütfen tekrar deneyin.",
        TaskSuggestionStatus.NotFound =>
            "Seçilen proje bulunamadı. Proje silinmiş olabilir; Yenile ile proje listesini güncelleyin.",
        TaskSuggestionStatus.InvalidInput => result.ErrorMessage ?? "Girilen bilgiler geçersiz.",
        _ => "Yapay zekâ önerileri alınamadı. Lütfen tekrar deneyin."
    };

    /// <summary>
    /// Seçilen (ve henüz eklenmemiş) önerileri onaydan sonra sırayla görev olarak kaydeder. Her kayıt ayrı DI
    /// scope'unda yapılır; sonuçlar satır satır işlenir. İptal, yürüyen kaydı yarıda kesmez, sonrakileri durdurur.
    /// </summary>
    private async Task AddSelectedAsync()
    {
        if (_activity != Activity.None || !IsAlive || _suggestionsProjectId is not { } projectId)
        {
            return;
        }

        _gridView.CloseEditor();
        var selected = _rows.Where(row => row.Selected && row.CanSelect).ToList();
        if (selected.Count == 0)
        {
            ShowBanner("Eklemek için en az bir öneri seçin.", BannerKind.Error);
            return;
        }

        var projectName = _projects.FirstOrDefault(project => project.Id == projectId)?.Name ?? "Seçili proje";
        var confirmation = XtraMessageBox.Show(
            FindForm(),
            $"\"{projectName}\" projesine {selected.Count} görev eklenecek." + Environment.NewLine + Environment.NewLine +
            "Görevler \"Yapılacak\" durumunda ve teslim tarihi olmadan oluşturulur. Devam edilsin mi?",
            "Seçilen Görevleri Ekle",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (confirmation != DialogResult.Yes || !IsAlive || _activity != Activity.None || _suggestionsProjectId != projectId)
        {
            return;
        }

        HideBanner();
        var ownerId = _session.RequireUser().Id;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _requestCts = stop;
        SetActivity(Activity.Importing);
        SetProgressText($"Görevler ekleniyor… 0 / {selected.Count}");
        var completed = 0;
        try
        {
            var summary = await TaskSuggestionImporter.ImportAsync(
                projectId,
                selected.Select(row => row.Suggestion).ToList(),
                request => _operations.RunInBackgroundAsync<IWorkItemService, ServiceResult<WorkItemDto>>(
                    (workItems, ct) => workItems.CreateWorkItemAsync(ownerId, request, ct),
                    CancellationToken.None),
                item =>
                {
                    var row = selected[item.Index];
                    if (item.WorkItemId is { } workItemId)
                    {
                        row.MarkAdded(workItemId);
                    }
                    else
                    {
                        row.MarkFailed(item.ErrorMessage ?? TaskSuggestionImporter.UnexpectedErrorMessage);
                    }

                    if (IsAlive)
                    {
                        completed++;
                        SetProgressText($"Görevler ekleniyor… {completed} / {selected.Count}");
                        RefreshRows();
                    }
                },
                stop.Token);

            if (IsAlive)
            {
                ShowImportSummary(summary);
            }
        }
        catch (Exception)
        {
            if (IsAlive)
            {
                ShowBanner(UnexpectedErrorMessage, BannerKind.Error);
            }
        }
        finally
        {
            _requestCts = null;
            if (IsAlive)
            {
                SetActivity(Activity.None);
                RefreshRows();
            }
        }
    }

    private void ShowImportSummary(TaskSuggestionImportSummary summary)
    {
        var parts = new List<string>();
        if (summary.CreatedCount > 0)
        {
            parts.Add($"{summary.CreatedCount} görev eklendi");
        }

        if (summary.FailedCount > 0)
        {
            parts.Add($"{summary.FailedCount} öneri eklenemedi");
        }

        if (summary.WasStopped)
        {
            parts.Add($"{summary.NotAttemptedCount} öneri iptal nedeniyle eklenmedi");
        }

        var text = string.Join(", ", parts) + ".";
        if (summary.FailedCount > 0 || summary.WasStopped)
        {
            text += " Eklenen görevler kaydedildi ve tekrar eklenmez; kalan önerileri seçip yeniden deneyebilirsiniz.";
            ShowBanner(text, summary.CreatedCount > 0 ? BannerKind.Warning : BannerKind.Error);
        }
        else
        {
            text += " Görevleri Görevler veya Kanban ekranında görebilirsiniz.";
            ShowBanner(text, BannerKind.Success);
        }
    }

    private void CancelRequest()
    {
        if (_activity is not (Activity.Generating or Activity.Importing) || _requestCts is not { IsCancellationRequested: false } request)
        {
            return;
        }

        request.Cancel();
        SetProgressText(_activity == Activity.Importing ? "Durduruluyor… Yürüyen kayıt tamamlanınca kalanlar eklenmeyecek." : "İptal ediliyor…");
        UpdateState();
    }

    private void SetAllSelected(bool selected)
    {
        if (_activity != Activity.None)
        {
            return;
        }

        _gridView.CloseEditor();
        foreach (var row in _rows.Where(row => row.CanSelect))
        {
            row.Selected = selected;
        }

        RefreshRows();
    }

    private void ClearSuggestions()
    {
        _rows = [];
        _suggestionsProjectId = null;
        BindRows();
    }

    private void BindRows()
    {
        _gridView.CloseEditor();
        _grid.DataSource = _rows;
        RefreshRows();
    }

    private void RefreshRows()
    {
        _gridView.RefreshData();
        var selected = _rows.Count(row => row.Selected && row.CanSelect);
        var added = _rows.Count(row => row.State == AiSuggestionState.Added);
        _suggestionCount.Text = _rows.Count == 0
            ? string.Empty
            : added > 0 ? $"{selected} seçili · {added} eklendi · toplam {_rows.Count}" : $"{selected} / {_rows.Count} seçili";
        UpdateState();
    }

    private void SetActivity(Activity activity)
    {
        _activity = activity;
        var showProgress = activity is Activity.Generating or Activity.Importing or Activity.Preparing;
        _progress.Visible = showProgress;
        _progressText.Visible = showProgress;
        if (activity == Activity.Generating)
        {
            SetProgressText(GeneratingMessage);
        }
        else if (activity == Activity.Preparing)
        {
            SetProgressText("İstek hazırlanıyor…");
        }

        UseWaitCursor = activity is Activity.LoadingProjects or Activity.Preparing;
        _gridView.Invalidate();
        UpdateState();
    }

    private void SetProgressText(string text) => _progressText.Text = text;

    private void UpdateState()
    {
        var idle = _activity == Activity.None;
        var hasProject = SelectedProject is not null;
        var hasRows = _rows.Count > 0;
        var anySelectable = _rows.Any(row => row.CanSelect);

        _projectSelector.Enabled = (idle || _activity == Activity.Generating) && _projects.Count > 0;
        _refreshButton.Enabled = idle;
        _goal.Enabled = idle;
        _count.Enabled = idle;
        _generateButton.Enabled = idle && hasProject && _aiConfigured != false;
        _cancelButton.Enabled = _activity is Activity.Generating or Activity.Importing && _requestCts is { IsCancellationRequested: false };
        _selectAllButton.Enabled = idle && hasRows && anySelectable;
        _clearSelectionButton.Enabled = idle && hasRows && anySelectable;
        _addButton.Enabled = idle && _rows.Any(row => row.Selected && row.CanSelect);
        _configNotice.Visible = _aiConfigured == false;
    }

    private void OnGoalChanged(object? sender, EventArgs e) => UpdateGoalCounter();

    private void UpdateGoalCounter()
    {
        var length = _goal.Text.Length;
        _goalCounter.Text = $"{length} / {GenerateTaskSuggestionsRequest.MaxGoalLength}";
        _goalCounter.Appearance.ForeColor = length >= GenerateTaskSuggestionsRequest.MaxGoalLength ? UiPalette.Warning : UiPalette.Muted;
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
    }

    private enum BannerKind
    {
        Info,
        Success,
        Warning,
        Error
    }

    private void ShowBanner(string message, BannerKind kind)
    {
        var (fore, back) = kind switch
        {
            BannerKind.Error => (UiPalette.Error, UiPalette.ErrorBackground),
            BannerKind.Warning => (UiPalette.Warning, UiPalette.WarningBackground),
            BannerKind.Success => (UiPalette.Success, UiPalette.SuccessBackground),
            _ => (UiPalette.Navy, UiPalette.InfoBackground)
        };
        _bannerText.Text = message;
        _bannerText.Appearance.ForeColor = fore;
        _banner.BackColor = back;
        _banner.Visible = true;
    }

    private void HideBanner() => _banner.Visible = false;

    private static LabelControl CreateNotice(string text, Color fore, Color back)
    {
        var label = UiFactory.CreateText(text, UiPalette.Small, fore, new Padding(0, 14, 0, 0));
        label.Padding = new Padding(10, 8, 10, 8);
        label.Appearance.BackColor = back;
        label.Appearance.Options.UseBackColor = true;
        return label;
    }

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
        header.Controls.Add(UiFactory.CreateText("AI Asistanı", UiPalette.PageTitle, UiPalette.Navy, new Padding(0)), 0, 0);
        header.Controls.Add(UiFactory.CreateText(
            "Projeniz için yapay zekâdan görev önerileri alın; beğendiklerinizi onaylayarak göreve dönüştürün.",
            UiPalette.Subtitle, UiPalette.Muted, new Padding(0, 2, 0, 0)), 0, 1);
        return header;
    }

    private CardPanel CreateRequestCard()
    {
        var card = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 16, 20, 16), AutoScroll = true };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 1,
            BackColor = Color.Transparent
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var projectRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0), BackColor = Color.Transparent };
        projectRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        projectRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        projectRow.Controls.Add(_projectSelector, 0, 0);
        projectRow.Controls.Add(_refreshButton, 1, 0);

        var countRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0), BackColor = Color.Transparent };
        countRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        countRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        countRow.Controls.Add(_count, 0, 0);
        var countHint = UiFactory.CreateText(
            $"{GenerateTaskSuggestionsRequest.MinCount}–{GenerateTaskSuggestionsRequest.MaxCount} arası",
            UiPalette.Small, UiPalette.Muted, new Padding(10, 0, 0, 0));
        countHint.Dock = DockStyle.None;
        countHint.AutoSizeMode = LabelAutoSizeMode.Default;
        countHint.Anchor = AnchorStyles.Left;
        countRow.Controls.Add(countHint, 1, 0);

        var buttons = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 16, 0, 0), BackColor = Color.Transparent };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
        buttons.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        buttons.Controls.Add(_generateButton, 0, 0);
        buttons.Controls.Add(_cancelButton, 1, 0);

        var title = UiFactory.CreateText("Öneri isteği", UiPalette.SectionTitle, UiPalette.Navy, new Padding(0, 0, 0, 2));
        var projectLabel = UiFactory.CreateFieldLabel("&Proje");
        var goalLabel = UiFactory.CreateFieldLabel("&Hedef");
        var countLabel = UiFactory.CreateFieldLabel("Öneri &sayısı");

        Control[] rows =
        [
            title, projectLabel, projectRow, goalLabel, _goal, _goalCounter, countLabel, countRow,
            _privacyNotice, _configNotice, buttons
        ];
        var tabIndex = 0;
        foreach (var control in rows)
        {
            control.TabIndex = tabIndex++;
            UiFactory.AddRow(layout, control);
        }

        card.Controls.Add(layout);
        return card;
    }

    private CardPanel CreateSuggestionsCard()
    {
        var card = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 14, 18, 14) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, BackColor = Color.Transparent };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 6,
            Margin = new Padding(0, 0, 0, 10),
            BackColor = Color.Transparent
        };
        for (var i = 0; i < 6; i++)
        {
            toolbar.ColumnStyles.Add(i == 2 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
        }

        var title = UiFactory.CreateText("Öneriler", UiPalette.SectionTitle, UiPalette.Navy, new Padding(0));
        title.Dock = DockStyle.None;
        title.AutoSizeMode = LabelAutoSizeMode.Default;
        title.Anchor = AnchorStyles.Left;
        toolbar.Controls.Add(title, 0, 0);
        toolbar.Controls.Add(_suggestionCount, 1, 0);
        toolbar.Controls.Add(new Panel { Width = 1, Height = 1, Margin = new Padding(0), BackColor = Color.Transparent }, 2, 0);
        toolbar.Controls.Add(_selectAllButton, 3, 0);
        toolbar.Controls.Add(_clearSelectionButton, 4, 0);
        toolbar.Controls.Add(_addButton, 5, 0);

        layout.Controls.Add(toolbar, 0, 0);
        layout.Controls.Add(_progress, 0, 1);
        layout.Controls.Add(_progressText, 0, 2);
        layout.Controls.Add(_grid, 0, 3);
        card.Controls.Add(layout);
        return card;
    }

    private (GridControl Grid, GridView View, GridColumn Selected, GridColumn Priority, GridColumn State) CreateGrid()
    {
        var grid = new GridControl { Dock = DockStyle.Fill, AccessibleName = "Görev önerileri" };
        var view = new GridView(grid);
        grid.MainView = view;
        grid.ViewCollection.Add(view);

        var check = new RepositoryItemCheckEdit();
        var memo = new RepositoryItemMemoEdit { WordWrap = true, ReadOnly = true };
        grid.RepositoryItems.AddRange([check, memo]);

        view.OptionsBehavior.AutoPopulateColumns = false;
        view.OptionsBehavior.Editable = true;
        view.OptionsBehavior.EditorShowMode = DevExpress.Utils.EditorShowMode.MouseDown;
        view.OptionsView.ShowGroupPanel = false;
        view.OptionsView.ShowIndicator = false;
        view.OptionsView.ColumnAutoWidth = true;
        view.OptionsView.RowAutoHeight = true;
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

        var selected = AddColumn(view, nameof(AiSuggestionRow.Selected), "Seç", 50);
        selected.ColumnEdit = check;
        selected.OptionsColumn.AllowEdit = true;
        selected.OptionsColumn.FixedWidth = true;
        AddColumn(view, nameof(AiSuggestionRow.Title), "Görev başlığı", 220);
        var description = AddColumn(view, nameof(AiSuggestionRow.Description), "Açıklama", 380);
        description.ColumnEdit = memo;
        var priority = AddColumn(view, nameof(AiSuggestionRow.PriorityText), "Öncelik", 100);
        priority.OptionsColumn.FixedWidth = true;
        var state = AddColumn(view, nameof(AiSuggestionRow.StateText), "Durum", 170);

        // Yalnızca seçim kutusu düzenlenir; eklenmiş öneri ve işlem sırasında düzenleme kapalı.
        view.ShowingEditor += (_, e) =>
            e.Cancel = _activity != Activity.None
                || view.FocusedColumn != selected
                || view.GetFocusedRow() is not AiSuggestionRow { CanSelect: true };
        check.EditValueChanged += (_, _) => view.PostEditor();
        view.CellValueChanged += (_, _) => RefreshRows();
        view.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Space && e.Modifiers == Keys.None && _activity == Activity.None
                && view.GetFocusedRow() is AiSuggestionRow { CanSelect: true } row && view.ActiveEditor is null)
            {
                row.Selected = !row.Selected;
                e.Handled = true;
                RefreshRows();
            }
        };
        view.RowCellStyle += (_, e) => StyleCell(view, e);
        view.CustomDrawCell += (_, e) => DrawPriorityBadge(view, e);
        view.CustomDrawEmptyForeground += (_, e) =>
        {
            if (view.RowCount > 0 || !_hasLoaded)
            {
                return;
            }

            e.Appearance.Font = UiPalette.Body;
            e.Appearance.ForeColor = UiPalette.Muted;
            e.Appearance.TextOptions.HAlignment = HorzAlignment.Center;
            e.Appearance.TextOptions.VAlignment = VertAlignment.Center;
            e.Appearance.TextOptions.WordWrap = WordWrap.Wrap;
            e.Appearance.DrawString(e.Cache, _activity == Activity.Generating ? GeneratingMessage : NoSuggestionsMessage, e.Bounds);
            e.Handled = true;
        };

        return (grid, view, selected, priority, state);
    }

    /// <summary>Eklenen öneriler soluk, durum sütunu eklendiyse yeşil, eklenemediyse kırmızı gösterilir.</summary>
    private void StyleCell(GridView view, RowCellStyleEventArgs e)
    {
        if (view.GetRow(e.RowHandle) is not AiSuggestionRow row)
        {
            return;
        }

        if (e.Column == _stateColumn)
        {
            e.Appearance.ForeColor = row.State switch
            {
                AiSuggestionState.Added => UiPalette.Success,
                AiSuggestionState.Failed => UiPalette.Error,
                _ => UiPalette.Muted
            };
            if (row.State != AiSuggestionState.Pending)
            {
                e.Appearance.Font = UiPalette.Label;
            }
        }
        else if (row.State == AiSuggestionState.Added)
        {
            e.Appearance.ForeColor = UiPalette.Muted;
        }
    }

    private void DrawPriorityBadge(GridView view, RowCellCustomDrawEventArgs e)
    {
        if (e.Column != _priorityColumn || view.GetRow(e.RowHandle) is not AiSuggestionRow row)
        {
            return;
        }

        var (fore, back) = WorkItemBadges.Priority(row.Priority);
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
            // Bekleyen öneri isteği ve kalan kayıtlar iptal edilir; geç gelen sonuçlar IsAlive ile yok sayılır.
            _lifetime.Cancel();
            if (_overlay is not null)
            {
                SplashScreenManager.CloseOverlayForm(_overlay);
                _overlay = null;
            }

            _projectSelector.SelectedIndexChanged -= OnProjectChanged;
            _goal.EditValueChanged -= OnGoalChanged;
            _lifetime.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Proje seçeneği; açıklama yalnızca bilgi amaçlı tutulur, onayda güncel değer yeniden okunur.</summary>
    private sealed record AiProjectOption(Guid Id, string Name, string? Description)
    {
        public override string ToString() => Name;
    }
}
