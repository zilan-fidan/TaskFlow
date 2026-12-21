using DevExpress.Utils;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;
using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.WorkItems;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Desktop.Session;
using TaskFlow.Desktop.Ui;
using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;
using TaskFlow.Infrastructure.DependencyInjection;

namespace TaskFlow.Desktop.Forms;

/// <summary>
/// Görev oluşturma ve düzenleme formu. Uzunluk sınırları <see cref="WorkItem"/> sabitlerinden gelir; asıl doğrulama
/// ve sahiplik kontrolü IWorkItemService'tedir.
/// <list type="bullet">
/// <item>Yeni görev Todo durumunda oluşturulur (servis kuralı); durum ve Kanban sırası bu formda değişmez.</item>
/// <item>Düzenlemede görevin projesi değiştirilemez.</item>
/// <item>Teslim tarihi yerel saatle gösterilir, servise UTC olarak iletilir; değiştirilmeyen tarih aynen korunur.</item>
/// </list>
/// Başarılı kayıtta <see cref="SavedWorkItem"/> doldurulur ve form <see cref="DialogResult.OK"/> ile kapanır.
/// </summary>
public sealed class WorkItemEditorForm : BusyFormBase
{
    private const int FieldWidth = 500;
    private const string DueDateFormat = "dd.MM.yyyy HH:mm";
    private const string SaveButtonText = "&Kaydet";

    private readonly ScopedOperationRunner _operations;
    private readonly CurrentUserSession _session;
    private readonly Guid? _workItemId;
    private readonly DateTime? _originalDueAtUtc;
    private readonly DateTime? _originalDueLocal;

    private readonly TableLayoutPanel _content;
    private readonly LookUpEdit _project;
    private readonly TextEdit _title;
    private readonly MemoEdit _description;
    private readonly ImageComboBoxEdit _priority;
    private readonly DateEdit _dueDate;
    private readonly SimpleButton _clearDueDate;
    private readonly LabelControl _titleCounter;
    private readonly LabelControl _descriptionCounter;
    private readonly LabelControl _message;
    private readonly SimpleButton _saveButton;
    private readonly SimpleButton _cancelButton;

    private WorkItemEditorForm(
        ScopedOperationRunner operations,
        CurrentUserSession session,
        IReadOnlyList<ProjectOption> projects,
        Guid? selectedProjectId,
        Guid? workItemId,
        string? title,
        string? description,
        WorkItemPriority priority,
        DateTime? dueAtUtc,
        WorkItemStatus? status)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _workItemId = workItemId;
        var isEdit = workItemId.HasValue;

        if (dueAtUtc is { } due)
        {
            _originalDueAtUtc = DateTime.SpecifyKind(due, DateTimeKind.Utc);
            _originalDueLocal = LocalDateTimeConverter.ToLocalWallClock(_originalDueAtUtc.Value, TimeZoneInfo.Local);
        }

        SuspendLayout();
        UiFactory.ConfigureDialog(this, isEdit ? "TaskFlow — Görevi Düzenle" : "TaskFlow — Yeni Görev");
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;

        _content = UiFactory.CreateContentTable();
        _content.Padding = new Padding(32, 24, 32, 22);
        _content.SuspendLayout();

        _project = CreateProjectLookUp(projects, selectedProjectId, readOnly: isEdit);

        _title = UiFactory.CreateTextEdit("Görev başlığı", "Örneğin: Veritabanı şemasını hazırla");
        _title.Width = FieldWidth;
        _title.Properties.MaxLength = WorkItem.MaxTitleLength;
        _title.Text = title ?? string.Empty;

        _description = new MemoEdit
        {
            Width = FieldWidth,
            Height = 120,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 0, 0, 2),
            AccessibleName = "Açıklama",
            Text = description ?? string.Empty
        };
        _description.Properties.MaxLength = WorkItem.MaxDescriptionLength;
        _description.Properties.ScrollBars = ScrollBars.Vertical;
        _description.Properties.WordWrap = true;
        _description.Properties.NullValuePrompt = "İsteğe bağlı: yapılacak işin ayrıntıları";
        _description.Properties.Appearance.Font = UiPalette.Body;
        _description.Properties.Appearance.Options.UseFont = true;

        _priority = CreatePriorityEdit(priority);
        _dueDate = CreateDueDateEdit(_originalDueLocal);
        _clearDueDate = UiFactory.CreateLinkButton("Te&mizle");
        _clearDueDate.Anchor = AnchorStyles.Left;
        _clearDueDate.Margin = new Padding(8, 0, 0, 0);

        _titleCounter = CreateCounter();
        _descriptionCounter = CreateCounter();
        _message = UiFactory.CreateMessageLabel();

        _saveButton = UiFactory.CreatePrimaryButton(SaveButtonText);
        _saveButton.Dock = DockStyle.None;
        _saveButton.Width = 140;
        _saveButton.Margin = new Padding(10, 0, 0, 0);
        _cancelButton = new SimpleButton
        {
            Text = "İptal",
            Width = 110,
            Height = 42,
            Margin = new Padding(0),
            DialogResult = DialogResult.Cancel
        };

        UiFactory.AddRow(_content, UiFactory.CreateText(
            isEdit ? "Görevi düzenle" : "Yeni görev", UiPalette.PageTitle, UiPalette.Navy, new Padding(0, 0, 0, 2)));
        UiFactory.AddRow(_content, UiFactory.CreateSubtitle(isEdit
            ? "Görevin başlığını, açıklamasını, önceliğini ve teslim tarihini güncelleyin."
            : "Yeni görev \"Yapılacak\" durumunda oluşturulur."));
        UiFactory.AddRow(_content, UiFactory.CreateFieldLabel("&Proje *"));
        UiFactory.AddRow(_content, _project);
        if (isEdit)
        {
            UiFactory.AddRow(_content, CreateHint("Görevin bağlı olduğu proje değiştirilemez."));
        }

        UiFactory.AddRow(_content, UiFactory.CreateFieldLabel("&Başlık *"));
        UiFactory.AddRow(_content, _title);
        UiFactory.AddRow(_content, _titleCounter);
        UiFactory.AddRow(_content, UiFactory.CreateFieldLabel("A&çıklama"));
        UiFactory.AddRow(_content, _description);
        UiFactory.AddRow(_content, _descriptionCounter);
        UiFactory.AddRow(_content, CreatePriorityAndDueRow());
        UiFactory.AddRow(_content, CreateHint(
            "Teslim tarihi isteğe bağlıdır; yerel saatinize göre gg.aa.yyyy ss:dd biçiminde girin veya takvimden seçin."));
        if (isEdit && status is { } currentStatus)
        {
            UiFactory.AddRow(_content, CreateHint(
                $"Durum: {currentStatus.ToTurkish()}. Durum, Kanban panosundan değiştirilecektir."));
        }

        UiFactory.AddRow(_content, _message);
        UiFactory.AddRow(_content, CreateButtonRow());

        Controls.Add(_content);
        Controls.Add(UiFactory.CreateAccentBar());

        for (var i = 0; i < _content.Controls.Count; i++)
        {
            _content.Controls[i].TabIndex = i;
        }

        _title.EditValueChanged += (_, _) => UpdateCounters();
        _description.EditValueChanged += (_, _) => UpdateCounters();
        _dueDate.EditValueChanged += (_, _) => _clearDueDate.Enabled = GetDueDateValue() is not null;
        _clearDueDate.Click += (_, _) =>
        {
            _dueDate.EditValue = null;
            _dueDate.Focus();
        };
        _saveButton.Click += async (_, _) => await SaveAsync();
        AcceptButton = _saveButton;
        CancelButton = _cancelButton;
        ActiveControl = !isEdit && _project.EditValue is null ? _project : _title;
        _clearDueDate.Enabled = GetDueDateValue() is not null;
        UpdateCounters();

        _content.ResumeLayout(false);
        _content.PerformLayout();
        ResumeLayout(false);
        PerformLayout();
    }

    /// <summary>Başarılı kayıttan sonra servisin döndürdüğü görev.</summary>
    public WorkItemDto? SavedWorkItem { get; private set; }

    /// <param name="projects">Kullanıcının kendi projeleri; boş olamaz.</param>
    /// <param name="selectedProjectId">Önceden seçilecek proje (örneğin ekrandaki proje filtresi).</param>
    public static WorkItemEditorForm ForCreate(
        ScopedOperationRunner operations,
        CurrentUserSession session,
        IReadOnlyList<ProjectOption> projects,
        Guid? selectedProjectId)
    {
        ArgumentNullException.ThrowIfNull(projects);
        if (projects.Count == 0)
        {
            throw new ArgumentException("Görev oluşturmak için en az bir proje gerekir.", nameof(projects));
        }

        var preselected = selectedProjectId is { } id && projects.Any(p => p.Id == id)
            ? id
            : projects.Count == 1 ? projects[0].Id : (Guid?)null;

        return new WorkItemEditorForm(
            operations, session, projects, preselected, workItemId: null, title: null, description: null,
            WorkItemPriority.Medium, dueAtUtc: null, status: null);
    }

    public static WorkItemEditorForm ForEdit(
        ScopedOperationRunner operations,
        CurrentUserSession session,
        Guid workItemId,
        ProjectOption project,
        string title,
        string? description,
        WorkItemPriority priority,
        DateTime? dueAtUtc,
        WorkItemStatus status)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (workItemId == Guid.Empty)
        {
            throw new ArgumentException("Görev kimliği boş olamaz.", nameof(workItemId));
        }

        return new WorkItemEditorForm(
            operations, session, [project], project.Id, workItemId, title, description, priority, dueAtUtc, status);
    }

    protected override Control BusyContainer => _content;

    protected override void ShowError(string message) => UiFactory.ShowMessage(_message, message);

    protected override void OnBusyChanged(bool isBusy) =>
        _saveButton.Text = isBusy ? "Kaydediliyor…" : SaveButtonText;

    /// <summary>
    /// Kayıt sürerken kullanıcı formu kapatamaz: aksi hâlde kayıt veritabanına yazılmış olsa bile liste
    /// yenilenmezdi. Uygulama/Windows kapanışı engellenmez; o durumda işlem iptal edilir.
    /// </summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (IsBusy && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
        }

        base.OnFormClosing(e);
    }

    private Task SaveAsync() => RunExclusiveAsync(async cancellationToken =>
    {
        UiFactory.ShowMessage(_message, null);

        if (_project.EditValue is not Guid projectId || projectId == Guid.Empty)
        {
            UiFactory.ShowMessage(_message, "Lütfen görevin ekleneceği projeyi seçin.");
            return _project;
        }

        var title = _title.Text;
        if (string.IsNullOrWhiteSpace(title))
        {
            UiFactory.ShowMessage(_message, "Görev başlığı boş olamaz.");
            return _title;
        }

        if (!TryGetDueAtUtc(out var dueAtUtc, out var dueError))
        {
            UiFactory.ShowMessage(_message, dueError);
            return _dueDate;
        }

        var description = _description.Text;
        var priority = _priority.EditValue is WorkItemPriority selected ? selected : WorkItemPriority.Medium;
        var ownerId = _session.RequireUser().Id;

        ServiceResult<WorkItemDto> result;
        if (_workItemId is { } workItemId)
        {
            var request = new UpdateWorkItemRequest
            {
                Title = title,
                Description = description,
                Priority = priority,
                DueAtUtc = dueAtUtc
            };
            result = await _operations.RunInBackgroundAsync<IWorkItemService, ServiceResult<WorkItemDto>>(
                (workItems, token) => workItems.UpdateWorkItemAsync(ownerId, workItemId, request, token),
                cancellationToken);
        }
        else
        {
            var request = new CreateWorkItemRequest
            {
                ProjectId = projectId,
                Title = title,
                Description = description,
                Priority = priority,
                DueAtUtc = dueAtUtc
            };
            result = await _operations.RunInBackgroundAsync<IWorkItemService, ServiceResult<WorkItemDto>>(
                (workItems, token) => workItems.CreateWorkItemAsync(ownerId, request, token),
                cancellationToken);
        }

        if (!IsAlive)
        {
            return null;
        }

        if (result.IsSuccess && result.Value is not null)
        {
            SavedWorkItem = result.Value;
            DialogResult = DialogResult.OK;
            return null;
        }

        UiFactory.ShowMessage(_message, result.ErrorMessage ?? "Görev kaydedilemedi. Lütfen tekrar deneyin.");
        return result.Status == ServiceResultStatus.InvalidInput ? _title : null;
    });

    /// <summary>
    /// Seçilen yerel teslim tarihini UTC'ye çevirir (Kind: Utc). Tarih seçilmemişse null.
    /// Dakika hassasiyetinde değişmemiş tarih, belirsiz saatlerde kayma olmaması için özgün UTC değeriyle korunur.
    /// </summary>
    private bool TryGetDueAtUtc(out DateTime? dueAtUtc, out string error)
    {
        error = string.Empty;
        dueAtUtc = null;

        if (GetDueDateValue() is not { } selected)
        {
            return true;
        }

        var local = TruncateToMinute(selected);
        if (_originalDueLocal is { } originalLocal && TruncateToMinute(originalLocal) == local)
        {
            dueAtUtc = _originalDueAtUtc;
            return true;
        }

        if (!LocalDateTimeConverter.TryToUtc(local, TimeZoneInfo.Local, out var utc))
        {
            error = "Seçilen saat, yaz saati geçişi nedeniyle saat diliminizde bulunmuyor. Lütfen farklı bir saat seçin.";
            return false;
        }

        dueAtUtc = utc;
        return true;
    }

    private DateTime? GetDueDateValue() =>
        _dueDate.EditValue is DateTime value && value != DateTime.MinValue ? value : null;

    private static DateTime TruncateToMinute(DateTime value) =>
        new(value.Year, value.Month, value.Day, value.Hour, value.Minute, 0, DateTimeKind.Unspecified);

    private void UpdateCounters()
    {
        _titleCounter.Text = $"{_title.Text.Length} / {WorkItem.MaxTitleLength}";
        _descriptionCounter.Text = $"{_description.Text.Length} / {WorkItem.MaxDescriptionLength}";
    }

    private static LookUpEdit CreateProjectLookUp(IReadOnlyList<ProjectOption> projects, Guid? selectedId, bool readOnly)
    {
        var lookUp = new LookUpEdit
        {
            Width = FieldWidth,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 0, 0, 2),
            AccessibleName = "Proje"
        };
        var properties = lookUp.Properties;
        properties.DataSource = projects;
        properties.ValueMember = nameof(ProjectOption.Id);
        properties.DisplayMember = nameof(ProjectOption.Name);
        properties.Columns.Add(new LookUpColumnInfo(nameof(ProjectOption.Name), "Proje"));
        properties.ShowHeader = false;
        properties.ShowFooter = false;
        properties.NullText = string.Empty;
        properties.NullValuePrompt = "Proje seçin";
        properties.SearchMode = SearchMode.AutoFilter;
        properties.DropDownRows = Math.Clamp(projects.Count, 1, 10);
        properties.Appearance.Font = UiPalette.Body;
        properties.Appearance.Options.UseFont = true;
        properties.ReadOnly = readOnly;
        lookUp.EditValue = selectedId;
        return lookUp;
    }

    private static ImageComboBoxEdit CreatePriorityEdit(WorkItemPriority selected)
    {
        var edit = new ImageComboBoxEdit
        {
            Width = 170,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 20, 0),
            AccessibleName = "Öncelik"
        };
        edit.Properties.TextEditStyle = TextEditStyles.DisableTextEditor;
        edit.Properties.Appearance.Font = UiPalette.Body;
        edit.Properties.Appearance.Options.UseFont = true;
        foreach (var priority in Enum.GetValues<WorkItemPriority>())
        {
            edit.Properties.Items.Add(new ImageComboBoxItem(DisplayNames.Priority(priority), priority));
        }

        edit.EditValue = selected;
        return edit;
    }

    private static DateEdit CreateDueDateEdit(DateTime? localValue)
    {
        var edit = new DateEdit
        {
            Width = 190,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0),
            AccessibleName = "Teslim tarihi ve saati"
        };
        var properties = edit.Properties;
        properties.CalendarTimeEditing = DefaultBoolean.True;
        properties.EditMask = DueDateFormat;
        properties.DisplayFormat.FormatType = FormatType.DateTime;
        properties.DisplayFormat.FormatString = DueDateFormat;
        properties.EditFormat.FormatType = FormatType.DateTime;
        properties.EditFormat.FormatString = DueDateFormat;
        properties.AllowNullInput = DefaultBoolean.True;
        properties.NullText = string.Empty;
        properties.NullValuePrompt = "Teslim tarihi yok";
        properties.Appearance.Font = UiPalette.Body;
        properties.Appearance.Options.UseFont = true;
        edit.EditValue = localValue;
        return edit;
    }

    private static LabelControl CreateCounter()
    {
        var label = UiFactory.CreateText(string.Empty, UiPalette.Small, UiPalette.Muted, new Padding(0, 2, 0, 0));
        label.Appearance.TextOptions.HAlignment = HorzAlignment.Far;
        label.Appearance.Options.UseTextOptions = true;
        return label;
    }

    private static LabelControl CreateHint(string text) =>
        UiFactory.CreateText(text, UiPalette.Small, UiPalette.Muted, new Padding(0, 4, 0, 0));

    private TableLayoutPanel CreatePriorityAndDueRow()
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 3,
            RowCount = 2,
            Margin = new Padding(0),
            BackColor = Color.Transparent
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        row.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var priorityLabel = UiFactory.CreateFieldLabel("Ö&ncelik");
        var dueLabel = UiFactory.CreateFieldLabel("Teslim &tarihi ve saati");

        row.Controls.Add(priorityLabel, 0, 0);
        row.Controls.Add(dueLabel, 1, 0);
        row.SetColumnSpan(dueLabel, 2);
        row.Controls.Add(_priority, 0, 1);
        row.Controls.Add(_dueDate, 1, 1);
        row.Controls.Add(_clearDueDate, 2, 1);
        for (var i = 0; i < row.Controls.Count; i++)
        {
            row.Controls[i].TabIndex = i;
        }

        return row;
    }

    private TableLayoutPanel CreateButtonRow()
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0, 16, 0, 0),
            BackColor = Color.Transparent
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        row.Controls.Add(new Panel { Width = 1, Height = 1, Margin = new Padding(0), BackColor = Color.Transparent }, 0, 0);
        row.Controls.Add(_cancelButton, 1, 0);
        row.Controls.Add(_saveButton, 2, 0);
        _cancelButton.TabIndex = 0;
        _saveButton.TabIndex = 1;
        return row;
    }
}
