using System.Globalization;
using DevExpress.Utils;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;
using DevExpress.XtraScheduler;
using TaskFlow.Application.Common;
using TaskFlow.Application.DTOs.Calendar;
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
/// Teslim tarihli görevlerin takvimi (DevExpress SchedulerControl + SchedulerDataStorage, bağımsız mod).
/// <list type="bullet">
/// <item>Görünür aralık (önceki/sonraki aya ait görünen günler dahil) <c>ActiveView.GetVisibleIntervals()</c>'tan
/// alınır; başlangıç ve bitiş <see cref="CalendarRangeCalculator"/> ile ayrı ayrı UTC'ye çevrilir ve servisin
/// [başlangıç, bitiş) kuralıyla sorgulanır.</item>
/// <item>Her yükleme önceki yüklemeyi iptal eder ve bir sürüm numarası taşır; eski sonuçlar yeni ekranı değiştirmez.
/// Scheduler olayları tek bir ertelenmiş yüklemede birleştirilir ve aynı aralık/proje tekrar yüklenmez.</item>
/// <item>Görevlerin süresi yoktur: etkinlik teslim anında başlar, aynı günü aşmayan kısa bir görsel süreyle çizilir
/// ve bitiş saati gösterilmez. Bu değerler veritabanına yazılmaz.</item>
/// <item>Yerleşik oluşturma, kopyalama, silme, sürükleme, boyutlandırma, yerinde düzenleme, form, flyout ve bağlam
/// menüsü kapalıdır; düzenleme mevcut WorkItemEditorForm ile yapılır.</item>
/// </list>
/// </summary>
public sealed class CalendarView : XtraUserControl
{
    private const string LoadErrorMessage = "Takvim yüklenemedi. Yenile düğmesiyle tekrar deneyebilirsiniz.";
    private const string ProjectsErrorMessage = "Projeler yüklenemedi; takvim tüm projelerle gösteriliyor.";
    private const string DetailErrorMessage = "Görev ayrıntıları alınamadı. Lütfen tekrar deneyin.";
    private const string EmptyRangeMessage = "Bu tarih aralığında teslim tarihi olan görev yok. Tarihsiz görevler takvimde gösterilmez.";
    private const string NoSelectionMessage = "Ayrıntıları görmek için takvimden bir görev seçin.";
    private const string WorkItemIdField = "TaskFlowWorkItemId";
    private const string RefreshText = "Yeni&le";

    private readonly ScopedOperationRunner _operations;
    private readonly CurrentUserSession _session;
    private readonly CancellationTokenSource _lifetime = new();

    private readonly SchedulerDataStorage _storage;
    private readonly SchedulerControl _scheduler;
    private readonly SimpleButton _previousButton;
    private readonly SimpleButton _todayButton;
    private readonly SimpleButton _nextButton;
    private readonly CheckButton _monthButton;
    private readonly CheckButton _weekButton;
    private readonly SimpleButton _refreshButton;
    private readonly ComboBoxEdit _projectFilter;
    private readonly LabelControl _caption;
    private readonly LabelControl _status;
    private readonly Panel _banner;
    private readonly LabelControl _bannerText;

    private readonly LabelControl _detailTitle;
    private readonly LabelControl _detailProject;
    private readonly LabelControl _detailStatus;
    private readonly LabelControl _detailPriority;
    private readonly LabelControl _detailDue;
    private readonly MemoEdit _detailDescription;
    private readonly LabelControl _detailPlaceholder;
    private readonly TableLayoutPanel _detailBody;
    private readonly SimpleButton _editButton;

    private readonly Dictionary<Appointment, CalendarItem> _itemsByAppointment = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Guid, CalendarItem> _itemsById = [];

    private IReadOnlyList<ProjectOption> _projects = [];
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _detailCts;
    private int _loadVersion;
    private int _detailVersion;
    private (DateTime Start, DateTime End, Guid? ProjectId)? _requestedKey;
    private bool _reloadScheduled;
    private bool _forceNextReload;
    private bool _suppressSchedulerEvents;
    private bool _suppressFilterEvents;
    private bool _isEditing;
    private Guid? _selectedId;
    private WorkItemDto? _selectedWorkItem;

    /// <summary>Takvimdeki bir görev: servis verisi, yerel teslim zamanı ve gecikme durumu.</summary>
    private sealed record CalendarItem(CalendarEventDto Event, DateTime LocalDue, bool IsOverdue);

    private sealed record FilterOption(string Text, Guid? ProjectId)
    {
        public override string ToString() => Text;
    }

    public CalendarView(ScopedOperationRunner operations, CurrentUserSession session)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _session = session ?? throw new ArgumentNullException(nameof(session));

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Appearance.BackColor = UiPalette.Surface;
        Appearance.Options.UseBackColor = true;

        _storage = new SchedulerDataStorage { EnableTimeZones = false };
        _scheduler = CreateScheduler(_storage);

        _previousButton = CreateNavButton("◀ Önceki", "Önceki dönem");
        _todayButton = CreateNavButton("&Bugün", "Bugüne git");
        _nextButton = CreateNavButton("Sonraki ▶", "Sonraki dönem");
        _monthButton = CreateViewButton("&Aylık");
        _weekButton = CreateViewButton("&Haftalık");
        _monthButton.Checked = true;
        _refreshButton = CreateNavButton(RefreshText, "Takvimi yenile");
        _refreshButton.Margin = new Padding(0);

        _projectFilter = new ComboBoxEdit
        {
            Width = 220,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 12, 0),
            AccessibleName = "Proje filtresi"
        };
        _projectFilter.Properties.TextEditStyle = TextEditStyles.DisableTextEditor;
        _projectFilter.Properties.DropDownRows = 12;
        _projectFilter.Properties.Appearance.Font = UiPalette.Body;
        _projectFilter.Properties.Appearance.Options.UseFont = true;
        PopulateProjectFilter(null);

        _caption = UiFactory.CreateText(string.Empty, UiPalette.SectionTitle, UiPalette.Navy, new Padding(8, 0, 12, 0));
        _caption.Dock = DockStyle.None;
        _caption.AutoSizeMode = LabelAutoSizeMode.Default;
        _caption.Anchor = AnchorStyles.Left;
        _caption.AccessibleName = "Görünen dönem";

        _status = UiFactory.CreateText(string.Empty, UiPalette.Small, UiPalette.Muted, new Padding(0, 0, 12, 0));
        _status.Dock = DockStyle.None;
        _status.AutoSizeMode = LabelAutoSizeMode.Default;
        _status.Anchor = AnchorStyles.Right;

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

        _detailTitle = UiFactory.CreateText(string.Empty, UiPalette.SectionTitle, UiPalette.Navy, new Padding(0, 0, 0, 10));
        _detailProject = CreateDetailValue();
        _detailStatus = CreateDetailValue();
        _detailPriority = CreateDetailValue();
        _detailDue = CreateDetailValue();
        _detailDescription = new MemoEdit
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 4, 0, 0),
            AccessibleName = "Görev açıklaması",
            Properties = { ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true }
        };
        _detailDescription.Properties.Appearance.Font = UiPalette.Small;
        _detailDescription.Properties.Appearance.Options.UseFont = true;
        _detailPlaceholder = UiFactory.CreateText(NoSelectionMessage, UiPalette.Body, UiPalette.Muted, new Padding(0, 8, 0, 0));
        _detailPlaceholder.Dock = DockStyle.Top;
        _editButton = UiFactory.CreatePrimaryButton("&Düzenle");
        _editButton.Dock = DockStyle.Bottom;
        _editButton.Margin = new Padding(0);
        _detailBody = CreateDetailBody();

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
        root.Controls.Add(CreateBody(), 0, 3);
        Controls.Add(root);

        _previousButton.Click += (_, _) => Navigate(-1);
        _nextButton.Click += (_, _) => Navigate(+1);
        _todayButton.Click += (_, _) => GoToToday();
        _monthButton.CheckedChanged += OnViewButtonChanged;
        _weekButton.CheckedChanged += OnViewButtonChanged;
        _refreshButton.Click += async (_, _) => await RefreshAsync();
        _editButton.Click += async (_, _) => await EditSelectedAsync();
        _projectFilter.SelectedIndexChanged += OnProjectFilterChanged;

        _scheduler.VisibleIntervalChanged += OnVisibleIntervalChanged;
        _scheduler.ActiveViewChanged += OnVisibleIntervalChanged;
        _scheduler.SelectionChanged += OnSchedulerSelectionChanged;
        _scheduler.EditAppointmentFormShowing += OnEditAppointmentFormShowing;
        _scheduler.PopupMenuShowing += OnPopupMenuShowing;
        _scheduler.InitAppointmentDisplayText += OnInitAppointmentDisplayText;
        _scheduler.AppointmentViewInfoCustomizing += OnAppointmentViewInfoCustomizing;

        SetStart(MonthStart(DateTime.Today));
        ShowDetails(null);
        UpdateCaption();
        ResumeLayout(false);
        PerformLayout();
    }

    private bool IsAlive => !IsDisposed && !Disposing && !_lifetime.IsCancellationRequested;

    private bool IsMonthView => _scheduler.ActiveViewType == SchedulerViewType.Month;

    private Guid? SelectedProjectId => (_projectFilter.SelectedItem as FilterOption)?.ProjectId;

    /// <summary>Projeleri ve görünen aralığın görevlerini yeniden yükler.</summary>
    public async Task RefreshAsync()
    {
        if (!IsAlive)
        {
            return;
        }

        _refreshButton.Enabled = false;
        try
        {
            await LoadProjectsAsync();
        }
        finally
        {
            if (IsAlive)
            {
                _refreshButton.Enabled = true;
            }
        }

        ScheduleReload(force: true);
    }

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
            case Keys.F5:
                _ = RefreshAsync();
                return true;
            case Keys.Control | Keys.Left:
                Navigate(-1);
                return true;
            case Keys.Control | Keys.Right:
                Navigate(+1);
                return true;
            case Keys.Control | Keys.T:
                GoToToday();
                return true;
            case Keys.Enter when _scheduler.ContainsFocus && _selectedWorkItem is not null:
                _ = EditSelectedAsync();
                return true;
            default:
                return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    // ---------------------------------------------------------------- Gezinme

    private static DateTime MonthStart(DateTime date) => new(date.Year, date.Month, 1);

    /// <summary>Haftanın pazartesisi (hafta pazartesi başlar).</summary>
    private static DateTime WeekStart(DateTime date) => date.Date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    /// <summary>Görünen aralığın orta günü; ay başlığı ve görünüm değişimi için referans.</summary>
    private DateTime VisibleMidpoint()
    {
        var (start, end) = VisibleRange();
        return start.AddDays((end - start).TotalDays / 2).Date;
    }

    private (DateTime Start, DateTime End) VisibleRange()
    {
        var intervals = _scheduler.ActiveView.GetVisibleIntervals();
        return (intervals.Start, intervals.End);
    }

    private void Navigate(int direction)
    {
        var mid = VisibleMidpoint();
        SetStart(IsMonthView
            ? MonthStart(mid).AddMonths(direction)
            : WeekStart(_scheduler.Start).AddDays(7 * direction));
    }

    private void GoToToday() => SetStart(IsMonthView ? MonthStart(DateTime.Today) : WeekStart(DateTime.Today));

    /// <summary>
    /// Başlangıcı programatik olarak değiştirir. Scheduler'ın aralık olayı tek bir ertelenmiş yüklemeye dönüşür;
    /// yükleme başlangıcı değiştirmediğinden olaylar birbirini tetiklemez.
    /// </summary>
    private void SetStart(DateTime start)
    {
        _suppressSchedulerEvents = true;
        try
        {
            _scheduler.Start = start;
        }
        finally
        {
            _suppressSchedulerEvents = false;
        }

        UpdateCaption();
        ScheduleReload(force: false);
    }

    private void OnViewButtonChanged(object? sender, EventArgs e)
    {
        if (sender is not CheckButton { Checked: true } button)
        {
            return;
        }

        var toMonth = ReferenceEquals(button, _monthButton);
        if (toMonth == IsMonthView)
        {
            return;
        }

        var (start, end) = VisibleRange();
        var today = DateTime.Today;
        var reference = today >= start && today < end ? today : VisibleMidpoint();

        _suppressSchedulerEvents = true;
        try
        {
            _scheduler.ActiveViewType = toMonth ? SchedulerViewType.Month : SchedulerViewType.FullWeek;
        }
        finally
        {
            _suppressSchedulerEvents = false;
        }

        SetStart(toMonth ? MonthStart(reference) : WeekStart(reference));
    }

    private void OnVisibleIntervalChanged(object? sender, EventArgs e)
    {
        if (_suppressSchedulerEvents)
        {
            return;
        }

        // Kullanıcı kaydırma veya scheduler içinden gezindi.
        UpdateCaption();
        ScheduleReload(force: false);
    }

    private void UpdateCaption()
    {
        var culture = UiFormats.Culture;
        if (IsMonthView)
        {
            _caption.Text = VisibleMidpoint().ToString("MMMM yyyy", culture);
            return;
        }

        var (start, end) = VisibleRange();
        var last = end.AddDays(-1);
        _caption.Text = start.Year != last.Year
            ? $"{start.ToString("d MMMM yyyy", culture)} – {last.ToString("d MMMM yyyy", culture)}"
            : start.Month != last.Month
                ? $"{start.ToString("d MMMM", culture)} – {last.ToString("d MMMM yyyy", culture)}"
                : $"{start.Day} – {last.ToString("d MMMM yyyy", culture)}";
    }

    // ---------------------------------------------------------------- Yükleme

    /// <summary>
    /// Aynı mesaj döngüsündeki birden çok olayı tek yüklemede birleştirir (Start, görünüm ve aralık olayları
    /// art arda gelebilir).
    /// </summary>
    private void ScheduleReload(bool force)
    {
        _forceNextReload |= force;
        if (_reloadScheduled || !IsAlive || !IsHandleCreated)
        {
            return;
        }

        _reloadScheduled = true;
        BeginInvoke(new Action(() =>
        {
            _reloadScheduled = false;
            var forceReload = _forceNextReload;
            _forceNextReload = false;
            _ = LoadRangeAsync(forceReload);
        }));
    }

    private async Task LoadRangeAsync(bool force)
    {
        if (!IsAlive)
        {
            return;
        }

        var (localStart, localEnd) = VisibleRange();
        var projectId = SelectedProjectId;
        var key = (localStart, localEnd, projectId);
        if (!force && _requestedKey == key)
        {
            return;
        }

        _requestedKey = key;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var token = _loadCts.Token;
        var version = ++_loadVersion;

        SetLoading(true);
        try
        {
            var (startUtc, endUtc) = CalendarRangeCalculator.ToUtcRange(localStart, localEnd, TimeZoneInfo.Local);
            var ownerId = _session.RequireUser().Id;
            var result = await _operations.RunInBackgroundAsync<ICalendarService, ServiceResult<IReadOnlyList<CalendarEventDto>>>(
                (calendar, ct) => calendar.GetEventsAsync(ownerId, startUtc, endUtc, projectId, ct),
                token);

            if (!IsAlive || version != _loadVersion)
            {
                return; // Daha yeni bir istek var; eski sonuç gösterilmez.
            }

            if (result.IsSuccess && result.Value is not null)
            {
                Bind(result.Value);
                return;
            }

            _requestedKey = null; // Aynı aralık tekrar denenebilsin.
            ShowBanner(result.ErrorMessage ?? LoadErrorMessage, isError: true);
            if (result.Status == ServiceResultStatus.NotFound && projectId is not null)
            {
                // Seçili proje artık yok: proje listesini güncelle ve tüm projelere dön.
                await LoadProjectsAsync();
                if (IsAlive && version == _loadVersion)
                {
                    PopulateProjectFilter(null);
                    ScheduleReload(force: true);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Yerini daha yeni bir yükleme aldı veya ekran kapatıldı.
        }
        catch (Exception)
        {
            if (IsAlive && version == _loadVersion)
            {
                _requestedKey = null;
                ShowBanner(LoadErrorMessage, isError: true);
            }
        }
        finally
        {
            if (IsAlive && version == _loadVersion)
            {
                SetLoading(false);
            }
        }
    }

    /// <summary>Takvim etkinliklerini servis sonucundan yeniden oluşturur.</summary>
    private void Bind(IReadOnlyList<CalendarEventDto> events)
    {
        var nowUtc = DateTime.UtcNow;
        var zone = TimeZoneInfo.Local;

        _suppressSchedulerEvents = true;
        _scheduler.BeginUpdate();
        try
        {
            _storage.Appointments.Clear();
            _itemsByAppointment.Clear();
            _itemsById.Clear();

            var appointments = new List<Appointment>(events.Count);
            foreach (var calendarEvent in events)
            {
                var dueUtc = DateTime.SpecifyKind(calendarEvent.DueAtUtc, DateTimeKind.Utc);
                var localDue = LocalDateTimeConverter.ToLocalWallClock(dueUtc, zone);
                var item = new CalendarItem(
                    calendarEvent,
                    localDue,
                    IsOverdue: calendarEvent.Status != WorkItemStatus.Done && dueUtc < nowUtc);

                var appointment = _storage.CreateAppointment(AppointmentType.Normal);
                appointment.Start = localDue;
                appointment.End = CalendarRangeCalculator.MarkerEnd(localDue, CalendarRangeCalculator.DefaultMarkerDuration);
                appointment.Subject = calendarEvent.Title;
                appointment.CustomFields[WorkItemIdField] = calendarEvent.WorkItemId;

                appointments.Add(appointment);
                _itemsByAppointment[appointment] = item;
                _itemsById[calendarEvent.WorkItemId] = item;
            }

            _storage.Appointments.AddRange(appointments.ToArray());
        }
        finally
        {
            _scheduler.EndUpdate();
            _suppressSchedulerEvents = false;
        }

        _status.Text = events.Count == 1 ? "1 görev" : $"{events.Count} görev";
        if (events.Count == 0)
        {
            ShowBanner(EmptyRangeMessage, isError: false);
        }
        else
        {
            HideBanner();
        }

        // Seçili görev yeni aralıkta yoksa ayrıntıları temizle.
        if (_selectedId is { } selected && !_itemsById.ContainsKey(selected))
        {
            ShowDetails(null);
        }
    }

    private async Task LoadProjectsAsync()
    {
        try
        {
            var ownerId = _session.RequireUser().Id;
            var result = await _operations.RunInBackgroundAsync<IProjectService, ServiceResult<IReadOnlyList<ProjectDto>>>(
                (projects, ct) => projects.GetProjectsAsync(ownerId, ct),
                _lifetime.Token);
            if (!IsAlive)
            {
                return;
            }

            if (!result.IsSuccess || result.Value is null)
            {
                ShowBanner(result.ErrorMessage ?? ProjectsErrorMessage, isError: true);
                return;
            }

            _projects = result.Value
                .Select(project => new ProjectOption(project.Id, project.Name))
                .OrderBy(project => project.Name, StringComparer.Create(UiFormats.Culture, ignoreCase: true))
                .ToList();
            PopulateProjectFilter(SelectedProjectId);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            if (IsAlive)
            {
                ShowBanner(ProjectsErrorMessage, isError: true);
            }
        }
    }

    private void PopulateProjectFilter(Guid? selectId)
    {
        _suppressFilterEvents = true;
        try
        {
            var items = _projectFilter.Properties.Items;
            items.BeginUpdate();
            try
            {
                items.Clear();
                items.Add(new FilterOption("Tüm projeler", null));
                foreach (var project in _projects)
                {
                    items.Add(new FilterOption(project.Name, project.Id));
                }
            }
            finally
            {
                items.EndUpdate();
            }

            var index = selectId is null ? 0 : _projects.ToList().FindIndex(project => project.Id == selectId) + 1;
            _projectFilter.SelectedIndex = Math.Max(0, index);
        }
        finally
        {
            _suppressFilterEvents = false;
        }
    }

    private void OnProjectFilterChanged(object? sender, EventArgs e)
    {
        if (!_suppressFilterEvents)
        {
            ScheduleReload(force: false);
        }
    }

    private void SetLoading(bool isLoading)
    {
        UseWaitCursor = isLoading;
        if (isLoading)
        {
            _status.Text = "Yükleniyor…";
        }
    }

    // ---------------------------------------------------------------- Ayrıntılar ve düzenleme

    private CalendarItem? FindItem(Appointment? appointment)
    {
        if (appointment is null)
        {
            return null;
        }

        if (_itemsByAppointment.TryGetValue(appointment, out var item))
        {
            return item;
        }

        return appointment.CustomFields[WorkItemIdField] is Guid id && _itemsById.TryGetValue(id, out var byId) ? byId : null;
    }

    private void OnSchedulerSelectionChanged(object? sender, EventArgs e)
    {
        if (_suppressSchedulerEvents)
        {
            return;
        }

        var appointment = _scheduler.SelectedAppointments.Count > 0 ? _scheduler.SelectedAppointments[0] : null;
        var item = FindItem(appointment);
        if (item?.Event.WorkItemId == _selectedId)
        {
            return;
        }

        ShowDetails(item);
        if (item is not null)
        {
            _ = LoadDetailAsync(item.Event.WorkItemId);
        }
    }

    /// <summary>Takvim verisini hemen gösterir; açıklama ve güncel değerler servisten ayrıca alınır.</summary>
    private void ShowDetails(CalendarItem? item)
    {
        _detailCts?.Cancel();
        _detailVersion++;
        _selectedId = item?.Event.WorkItemId;
        _selectedWorkItem = null;

        _detailPlaceholder.Visible = item is null;
        _detailBody.Visible = item is not null;
        _editButton.Enabled = false;
        if (item is null)
        {
            return;
        }

        var calendarEvent = item.Event;
        _detailTitle.Text = calendarEvent.Title;
        _detailProject.Text = calendarEvent.ProjectName;
        SetStatusText(calendarEvent.Status, item.IsOverdue);
        SetPriorityText(calendarEvent.Priority);
        SetDueText(item.LocalDue, item.IsOverdue);
        _detailDescription.Text = "Yükleniyor…";
    }

    private async Task LoadDetailAsync(Guid workItemId)
    {
        _detailCts?.Dispose();
        _detailCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var token = _detailCts.Token;
        var version = _detailVersion;

        try
        {
            var result = await FetchWorkItemAsync(workItemId, token);
            if (!IsAlive || version != _detailVersion)
            {
                return;
            }

            if (result.IsSuccess && result.Value is { } workItem)
            {
                ApplyWorkItem(workItem);
                return;
            }

            _detailDescription.Text = string.Empty;
            ShowBanner(result.ErrorMessage ?? DetailErrorMessage, isError: true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            if (IsAlive && version == _detailVersion)
            {
                _detailDescription.Text = string.Empty;
                ShowBanner(DetailErrorMessage, isError: true);
            }
        }
    }

    /// <summary>Görevi sahiplik kontrollü servisten getirir.</summary>
    private Task<ServiceResult<WorkItemDto>> FetchWorkItemAsync(Guid workItemId, CancellationToken token)
    {
        var ownerId = _session.RequireUser().Id;
        return _operations.RunInBackgroundAsync<IWorkItemService, ServiceResult<WorkItemDto>>(
            (workItems, ct) => workItems.GetWorkItemAsync(ownerId, workItemId, ct),
            token);
    }

    private void ApplyWorkItem(WorkItemDto workItem)
    {
        _selectedWorkItem = workItem;
        var isOverdue = workItem.Status != WorkItemStatus.Done
            && workItem.DueAtUtc is { } due
            && DateTime.SpecifyKind(due, DateTimeKind.Utc) < DateTime.UtcNow;

        _detailTitle.Text = workItem.Title;
        SetStatusText(workItem.Status, isOverdue);
        SetPriorityText(workItem.Priority);
        if (workItem.DueAtUtc is { } dueUtc)
        {
            SetDueText(LocalDateTimeConverter.ToLocalWallClock(DateTime.SpecifyKind(dueUtc, DateTimeKind.Utc), TimeZoneInfo.Local), isOverdue);
        }
        else
        {
            _detailDue.Text = "Teslim tarihi yok";
            _detailDue.Appearance.ForeColor = UiPalette.Muted;
        }

        _detailDescription.Text = string.IsNullOrWhiteSpace(workItem.Description) ? "Açıklama yok." : workItem.Description;
        _editButton.Enabled = !_isEditing;
    }

    private void SetStatusText(WorkItemStatus status, bool isOverdue)
    {
        var (fore, _) = EventColors(status, isOverdue);
        _detailStatus.Text = isOverdue ? $"{status.ToTurkish()} · Gecikti" : status.ToTurkish();
        _detailStatus.Appearance.ForeColor = fore;
    }

    private void SetPriorityText(WorkItemPriority priority)
    {
        _detailPriority.Text = DisplayNames.Priority(priority);
        _detailPriority.Appearance.ForeColor = WorkItemBadges.Priority(priority).Fore;
    }

    private void SetDueText(DateTime localDue, bool isOverdue)
    {
        _detailDue.Text = localDue.ToString("dddd, d MMMM yyyy HH:mm", UiFormats.Culture);
        _detailDue.Appearance.ForeColor = isOverdue ? UiPalette.Error : UiPalette.Navy;
    }

    private void OnEditAppointmentFormShowing(object? sender, AppointmentFormEventArgs e)
    {
        // Yerleşik form hiçbir zaman gösterilmez; takvimdeki bir görevse mevcut düzenleme formu açılır.
        e.Handled = true;
        if (FindItem(e.Appointment) is { } item && !_isEditing)
        {
            BeginInvoke(new Action(() => _ = EditAsync(item.Event.WorkItemId, item.Event.ProjectName)));
        }
    }

    private Task EditSelectedAsync()
    {
        if (_selectedId is not { } id || !_itemsById.TryGetValue(id, out var item))
        {
            return Task.CompletedTask;
        }

        return EditAsync(id, item.Event.ProjectName);
    }

    /// <summary>
    /// Görevi servisten güncel hâliyle alır, WorkItemEditorForm ile düzenler; başarılı kayıttan sonra takvimi ve
    /// ayrıntıları yeniler.
    /// </summary>
    private async Task EditAsync(Guid workItemId, string projectName)
    {
        if (_isEditing || !IsAlive)
        {
            return;
        }

        _isEditing = true;
        _editButton.Enabled = false;
        try
        {
            var result = await FetchWorkItemAsync(workItemId, _lifetime.Token);
            if (!IsAlive)
            {
                return;
            }

            if (!result.IsSuccess || result.Value is not { } workItem)
            {
                ShowBanner(result.ErrorMessage ?? DetailErrorMessage, isError: true);
                ScheduleReload(force: true);
                return;
            }

            using var editor = WorkItemEditorForm.ForEdit(
                _operations,
                _session,
                workItem.Id,
                new ProjectOption(workItem.ProjectId, projectName),
                workItem.Title,
                workItem.Description,
                workItem.Priority,
                workItem.DueAtUtc,
                workItem.Status);
            if (editor.ShowDialog(FindForm()) != DialogResult.OK || editor.SavedWorkItem is not { } saved || !IsAlive)
            {
                return;
            }

            ShowBanner($"\"{saved.Title}\" görevi güncellendi.", isError: false);
            if (_selectedId == saved.Id)
            {
                ApplyWorkItem(saved);
            }

            ScheduleReload(force: true);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            if (IsAlive)
            {
                ShowBanner(DetailErrorMessage, isError: true);
            }
        }
        finally
        {
            _isEditing = false;
            if (IsAlive)
            {
                _editButton.Enabled = _selectedWorkItem is not null;
            }
        }
    }

    // ---------------------------------------------------------------- Scheduler görünümü

    private void OnPopupMenuShowing(object? sender, PopupMenuShowingEventArgs e) => e.Allow = false;

    private void OnInitAppointmentDisplayText(object? sender, AppointmentDisplayTextEventArgs e)
    {
        if (FindItem(e.Appointment) is not { } item)
        {
            return;
        }

        var calendarEvent = item.Event;
        e.Text = $"{calendarEvent.Title} · {calendarEvent.ProjectName}";
        e.Description =
            $"Teslim: {item.LocalDue.ToString("HH:mm", UiFormats.Culture)} · " +
            $"{DisplayNames.Priority(calendarEvent.Priority)} öncelik · " +
            (item.IsOverdue ? $"{calendarEvent.Status.ToTurkish()} (gecikti)" : calendarEvent.Status.ToTurkish());
    }

    /// <summary>Durum renkleri; yalnızca başlangıç (teslim) saati gösterilir, görsel bitiş gizlenir.</summary>
    private void OnAppointmentViewInfoCustomizing(object? sender, AppointmentViewInfoCustomizingEventArgs e)
    {
        if (FindItem(e.ViewInfo.Appointment) is not { } item)
        {
            return;
        }

        var (fore, back) = EventColors(item.Event.Status, item.IsOverdue);
        e.ViewInfo.ShowStartTime = true;
        e.ViewInfo.ShowEndTime = false;
        e.ViewInfo.Appearance.BackColor = back;
        e.ViewInfo.Appearance.ForeColor = fore;
        e.ViewInfo.Appearance.Options.UseBackColor = true;
        e.ViewInfo.Appearance.Options.UseForeColor = true;
    }

    /// <summary>Yapılacak gri, Devam Ediyor mavi, Tamamlandı yeşil; geciken ve tamamlanmamış kırmızı.</summary>
    private static (Color Fore, Color Back) EventColors(WorkItemStatus status, bool isOverdue) =>
        isOverdue ? (UiPalette.Error, UiPalette.ErrorBackground) : WorkItemBadges.Status(status);

    private static SchedulerControl CreateScheduler(SchedulerDataStorage storage)
    {
        var scheduler = new SchedulerControl
        {
            Dock = DockStyle.Fill,
            DataStorage = storage,
            ActiveViewType = SchedulerViewType.Month,
            AccessibleName = "Görev takvimi"
        };

        scheduler.OptionsView.FirstDayOfWeek = FirstDayOfWeek.Monday;
        scheduler.OptionsView.ToolTipVisibility = ToolTipVisibility.Never;

        // Görevler takvimden değiştirilemez; tüm yerleşik değişiklik yolları kapalı.
        var customization = scheduler.OptionsCustomization;
        customization.AllowAppointmentCreate = UsedAppointmentType.None;
        customization.AllowAppointmentCopy = UsedAppointmentType.None;
        customization.AllowAppointmentDelete = UsedAppointmentType.None;
        customization.AllowAppointmentDrag = UsedAppointmentType.None;
        customization.AllowAppointmentDragBetweenResources = UsedAppointmentType.None;
        customization.AllowAppointmentResize = UsedAppointmentType.None;
        customization.AllowAppointmentEdit = UsedAppointmentType.None;
        customization.AllowInplaceEditor = UsedAppointmentType.None;
        customization.AllowAppointmentMultiSelect = false;
        customization.AllowAppointmentConflicts = AppointmentConflictsMode.Allowed;
        // Çift tıklama EditAppointmentFormShowing olayını tetiklesin; olay yerleşik formu her zaman engeller.
        customization.AllowDisplayAppointmentForm = AllowDisplayAppointmentForm.Always;
        customization.AllowDisplayAppointmentFlyout = false;

        // Ay görünümü her zaman 6 hafta: önceki/sonraki aya ait günler dahil ayın tamamı görünür.
        scheduler.MonthView.WeekCount = 6;
        scheduler.MonthView.ShowWeekend = true;
        scheduler.FullWeekView.ShowWorkTimeOnly = false;
        scheduler.FullWeekView.TopRowTime = TimeSpan.FromHours(8);

        return scheduler;
    }

    // ---------------------------------------------------------------- Yerleşim

    private void ShowBanner(string message, bool isError)
    {
        _bannerText.Text = message;
        _bannerText.Appearance.ForeColor = isError ? UiPalette.Error : UiPalette.Navy;
        _banner.BackColor = isError ? UiPalette.ErrorBackground : UiPalette.InfoBackground;
        _banner.Visible = true;
    }

    private void HideBanner() => _banner.Visible = false;

    private static SimpleButton CreateNavButton(string text, string accessibleName) => new()
    {
        Text = text,
        AutoSize = false,
        Size = new Size(96, 34),
        Anchor = AnchorStyles.Left,
        Margin = new Padding(0, 0, 6, 0),
        AccessibleName = accessibleName
    };

    private static CheckButton CreateViewButton(string text) => new()
    {
        Text = text,
        AutoSize = false,
        Size = new Size(90, 34),
        Anchor = AnchorStyles.Right,
        Margin = new Padding(0, 0, 6, 0),
        GroupIndex = 1
    };

    private static LabelControl CreateDetailValue()
    {
        var label = UiFactory.CreateText(string.Empty, UiPalette.Body, UiPalette.Navy, new Padding(0, 0, 0, 8));
        return label;
    }

    private TableLayoutPanel CreateHeader()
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
        header.Controls.Add(UiFactory.CreateText("Takvim", UiPalette.PageTitle, UiPalette.Navy, new Padding(0)), 0, 0);
        header.Controls.Add(UiFactory.CreateText(
            "Teslim tarihi olan görevlerinizi aylık veya haftalık görün. Kısayollar: Ctrl+←/→ gezinme, Ctrl+T bugün, F5 yenile.",
            UiPalette.Subtitle, UiPalette.Muted, new Padding(0, 2, 0, 0)), 0, 1);
        return header;
    }

    private TableLayoutPanel CreateToolbar()
    {
        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 10,
            RowCount = 1,
            Margin = new Padding(0, 0, 12, 12),
            BackColor = Color.Transparent
        };
        for (var i = 0; i < 10; i++)
        {
            toolbar.ColumnStyles.Add(i == 4 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
        }

        toolbar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        toolbar.Controls.Add(_previousButton, 0, 0);
        toolbar.Controls.Add(_todayButton, 1, 0);
        toolbar.Controls.Add(_nextButton, 2, 0);
        toolbar.Controls.Add(_caption, 3, 0);
        toolbar.Controls.Add(new Panel { Width = 1, Height = 1, Margin = new Padding(0), BackColor = Color.Transparent }, 4, 0);
        toolbar.Controls.Add(_status, 5, 0);
        toolbar.Controls.Add(_projectFilter, 6, 0);
        toolbar.Controls.Add(_monthButton, 7, 0);
        toolbar.Controls.Add(_weekButton, 8, 0);
        toolbar.Controls.Add(_refreshButton, 9, 0);
        return toolbar;
    }

    private TableLayoutPanel CreateBody()
    {
        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = Color.Transparent
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var schedulerCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(1) };
        schedulerCard.Controls.Add(_scheduler);

        var detailCard = new CardPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 12, 12) };
        var detailTitle = UiFactory.CreateText("Görev ayrıntıları", UiPalette.Label, UiPalette.Muted, new Padding(0));
        detailTitle.Dock = DockStyle.Top;
        detailTitle.Padding = new Padding(0, 0, 0, 10);

        // Dock sırası: son eklenen önce yerleşir.
        detailCard.Controls.Add(_detailBody);
        detailCard.Controls.Add(_detailPlaceholder);
        detailCard.Controls.Add(_editButton);
        detailCard.Controls.Add(detailTitle);

        body.Controls.Add(schedulerCard, 0, 0);
        body.Controls.Add(detailCard, 1, 0);
        return body;
    }

    private TableLayoutPanel CreateDetailBody()
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            Margin = new Padding(0),
            Padding = new Padding(0, 0, 0, 12),
            BackColor = Color.Transparent
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        void AddRow(Control control, SizeType sizeType = SizeType.AutoSize)
        {
            table.RowStyles.Add(new RowStyle(sizeType, 100));
            table.Controls.Add(control, 0, table.RowCount++);
        }

        AddRow(_detailTitle);
        AddRow(CreateDetailCaption("Proje"));
        AddRow(_detailProject);
        AddRow(CreateDetailCaption("Durum"));
        AddRow(_detailStatus);
        AddRow(CreateDetailCaption("Öncelik"));
        AddRow(_detailPriority);
        AddRow(CreateDetailCaption("Teslim (yerel saat)"));
        AddRow(_detailDue);
        AddRow(CreateDetailCaption("Açıklama"));
        AddRow(_detailDescription, SizeType.Percent);
        return table;
    }

    private static LabelControl CreateDetailCaption(string text) =>
        UiFactory.CreateText(text, UiPalette.Small, UiPalette.Muted, new Padding(0, 0, 0, 2));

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
            _loadCts?.Cancel();
            _detailCts?.Cancel();

            _scheduler.VisibleIntervalChanged -= OnVisibleIntervalChanged;
            _scheduler.ActiveViewChanged -= OnVisibleIntervalChanged;
            _scheduler.SelectionChanged -= OnSchedulerSelectionChanged;
            _scheduler.EditAppointmentFormShowing -= OnEditAppointmentFormShowing;
            _scheduler.PopupMenuShowing -= OnPopupMenuShowing;
            _scheduler.InitAppointmentDisplayText -= OnInitAppointmentDisplayText;
            _scheduler.AppointmentViewInfoCustomizing -= OnAppointmentViewInfoCustomizing;
            _monthButton.CheckedChanged -= OnViewButtonChanged;
            _weekButton.CheckedChanged -= OnViewButtonChanged;
            _projectFilter.SelectedIndexChanged -= OnProjectFilterChanged;
        }

        base.Dispose(disposing);

        if (disposing)
        {
            // Scheduler kontrolü base.Dispose ile kapatıldıktan sonra depolama bileşeni bırakılır.
            _storage.Dispose();
            _loadCts?.Dispose();
            _detailCts?.Dispose();
            _lifetime.Dispose();
        }
    }
}
