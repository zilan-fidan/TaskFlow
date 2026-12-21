using DevExpress.XtraEditors;
using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Projects;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Desktop.Session;
using TaskFlow.Desktop.Ui;
using TaskFlow.Domain.Entities;
using TaskFlow.Infrastructure.DependencyInjection;

namespace TaskFlow.Desktop.Forms;

/// <summary>
/// Proje oluşturma ve düzenleme formu. Uzunluk sınırları <see cref="Project"/> sabitlerinden gelir; asıl doğrulama
/// ve sahiplik kontrolü IProjectService'tedir. Başarılı kayıtta <see cref="SavedProject"/> doldurulur ve form
/// <see cref="DialogResult.OK"/> ile kapanır; başarısız kayıtta servis mesajı gösterilir ve form açık kalır.
/// </summary>
public sealed class ProjectEditorForm : BusyFormBase
{
    private const int FieldWidth = 480;

    private readonly ScopedOperationRunner _operations;
    private readonly CurrentUserSession _session;
    private readonly Guid? _projectId;
    private readonly string _saveButtonText;

    private readonly TableLayoutPanel _content;
    private readonly TextEdit _name;
    private readonly MemoEdit _description;
    private readonly LabelControl _nameCounter;
    private readonly LabelControl _descriptionCounter;
    private readonly LabelControl _message;
    private readonly SimpleButton _saveButton;
    private readonly SimpleButton _cancelButton;

    private ProjectEditorForm(
        ScopedOperationRunner operations,
        CurrentUserSession session,
        Guid? projectId,
        string? name,
        string? description)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _projectId = projectId;
        var isEdit = projectId.HasValue;
        _saveButtonText = "&Kaydet";

        SuspendLayout();
        UiFactory.ConfigureDialog(this, isEdit ? "TaskFlow — Projeyi Düzenle" : "TaskFlow — Yeni Proje");
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;

        _content = UiFactory.CreateContentTable();
        _content.Padding = new Padding(32, 26, 32, 24);
        _content.SuspendLayout();

        _name = UiFactory.CreateTextEdit("Proje adı", "Örneğin: Dönem projesi");
        _name.Width = FieldWidth;
        _name.Properties.MaxLength = Project.MaxNameLength;
        _name.Text = name ?? string.Empty;

        _description = new MemoEdit
        {
            Width = FieldWidth,
            Height = 160,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 0, 0, 2),
            AccessibleName = "Açıklama",
            Text = description ?? string.Empty
        };
        _description.Properties.MaxLength = Project.MaxDescriptionLength;
        _description.Properties.ScrollBars = ScrollBars.Vertical;
        _description.Properties.WordWrap = true;
        _description.Properties.NullValuePrompt = "İsteğe bağlı: projenin amacı ve kapsamı";
        _description.Properties.Appearance.Font = UiPalette.Body;
        _description.Properties.Appearance.Options.UseFont = true;

        _nameCounter = CreateCounter();
        _descriptionCounter = CreateCounter();
        _message = UiFactory.CreateMessageLabel();

        _saveButton = UiFactory.CreatePrimaryButton(_saveButtonText);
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

        UiFactory.AddRow(_content, CreateHeading(isEdit ? "Projeyi düzenle" : "Yeni proje"));
        UiFactory.AddRow(_content, UiFactory.CreateSubtitle(isEdit
            ? "Proje adını ve açıklamasını güncelleyin."
            : "Projeniz için bir ad ve isteğe bağlı bir açıklama girin."));
        UiFactory.AddRow(_content, UiFactory.CreateFieldLabel("Proje &adı *"));
        UiFactory.AddRow(_content, _name);
        UiFactory.AddRow(_content, _nameCounter);
        UiFactory.AddRow(_content, UiFactory.CreateFieldLabel("A&çıklama"));
        UiFactory.AddRow(_content, _description);
        UiFactory.AddRow(_content, _descriptionCounter);
        UiFactory.AddRow(_content, _message);
        UiFactory.AddRow(_content, CreateButtonRow());

        Controls.Add(_content);
        Controls.Add(UiFactory.CreateAccentBar());

        for (var i = 0; i < _content.Controls.Count; i++)
        {
            _content.Controls[i].TabIndex = i;
        }

        _name.EditValueChanged += (_, _) => UpdateCounters();
        _description.EditValueChanged += (_, _) => UpdateCounters();
        _saveButton.Click += async (_, _) => await SaveAsync();
        AcceptButton = _saveButton;
        CancelButton = _cancelButton;
        ActiveControl = _name;
        UpdateCounters();

        _content.ResumeLayout(false);
        _content.PerformLayout();
        ResumeLayout(false);
        PerformLayout();
    }

    /// <summary>Başarılı kayıttan sonra servisin döndürdüğü proje.</summary>
    public ProjectDto? SavedProject { get; private set; }

    public static ProjectEditorForm ForCreate(ScopedOperationRunner operations, CurrentUserSession session) =>
        new(operations, session, projectId: null, name: null, description: null);

    public static ProjectEditorForm ForEdit(
        ScopedOperationRunner operations,
        CurrentUserSession session,
        Guid projectId,
        string name,
        string? description)
    {
        if (projectId == Guid.Empty)
        {
            throw new ArgumentException("Proje kimliği boş olamaz.", nameof(projectId));
        }

        return new ProjectEditorForm(operations, session, projectId, name, description);
    }

    protected override Control BusyContainer => _content;

    protected override void ShowError(string message) => UiFactory.ShowMessage(_message, message);

    protected override void OnBusyChanged(bool isBusy) =>
        _saveButton.Text = isBusy ? "Kaydediliyor…" : _saveButtonText;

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

        var name = _name.Text;
        var description = _description.Text;
        if (string.IsNullOrWhiteSpace(name))
        {
            UiFactory.ShowMessage(_message, "Proje adı boş olamaz.");
            return _name;
        }

        var ownerId = _session.RequireUser().Id;
        ServiceResult<ProjectDto> result;
        if (_projectId is { } projectId)
        {
            var request = new UpdateProjectRequest { Name = name, Description = description };
            result = await _operations.RunInBackgroundAsync<IProjectService, ServiceResult<ProjectDto>>(
                (projects, token) => projects.UpdateProjectAsync(ownerId, projectId, request, token),
                cancellationToken);
        }
        else
        {
            var request = new CreateProjectRequest { Name = name, Description = description };
            result = await _operations.RunInBackgroundAsync<IProjectService, ServiceResult<ProjectDto>>(
                (projects, token) => projects.CreateProjectAsync(ownerId, request, token),
                cancellationToken);
        }

        if (!IsAlive)
        {
            return null;
        }

        if (result.IsSuccess && result.Value is not null)
        {
            SavedProject = result.Value;
            DialogResult = DialogResult.OK;
            return null;
        }

        UiFactory.ShowMessage(_message, result.ErrorMessage ?? "Proje kaydedilemedi. Lütfen tekrar deneyin.");
        return result.Status == ServiceResultStatus.InvalidInput ? _name : null;
    });

    private void UpdateCounters()
    {
        _nameCounter.Text = $"{_name.Text.Length} / {Project.MaxNameLength}";
        _descriptionCounter.Text = $"{_description.Text.Length} / {Project.MaxDescriptionLength}";
    }

    private static LabelControl CreateCounter()
    {
        var label = UiFactory.CreateText(string.Empty, UiPalette.Small, UiPalette.Muted, new Padding(0, 2, 0, 0));
        label.Appearance.TextOptions.HAlignment = DevExpress.Utils.HorzAlignment.Far;
        label.Appearance.Options.UseTextOptions = true;
        return label;
    }

    private static LabelControl CreateHeading(string text) =>
        UiFactory.CreateText(text, UiPalette.PageTitle, UiPalette.Navy, new Padding(0, 0, 0, 2));

    private TableLayoutPanel CreateButtonRow()
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0, 18, 0, 0),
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
