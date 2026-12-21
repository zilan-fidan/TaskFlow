using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;

namespace TaskFlow.Domain.Tests;

public class NotificationTests
{
    private static readonly Guid ValidUserId = Guid.CreateVersion7();
    private static readonly Guid ValidWorkItemId = Guid.CreateVersion7();

    private static Notification CreateNotification() =>
        new(ValidUserId, "Görev yaklaşıyor", "Görevin bitiş tarihi yarın.", NotificationType.DueSoon, ValidWorkItemId);

    // Creation

    [Fact]
    public void Constructor_WithValidArguments_CreatesNotification()
    {
        // Arrange
        var before = DateTime.UtcNow;

        // Act
        var notification = new Notification(
            ValidUserId, "Görev gecikti", "Görevin süresi doldu.", NotificationType.Overdue, ValidWorkItemId);
        var after = DateTime.UtcNow;

        // Assert
        Assert.NotEqual(Guid.Empty, notification.Id);
        Assert.Equal(ValidUserId, notification.UserId);
        Assert.Equal(ValidWorkItemId, notification.WorkItemId);
        Assert.Equal("Görev gecikti", notification.Title);
        Assert.Equal("Görevin süresi doldu.", notification.Message);
        Assert.Equal(NotificationType.Overdue, notification.Type);
        Assert.InRange(notification.CreatedAtUtc, before, after);
        Assert.Equal(DateTimeKind.Utc, notification.CreatedAtUtc.Kind);
    }

    [Fact]
    public void Constructor_WithoutWorkItemId_SetsWorkItemIdToNull()
    {
        // Act
        var notification = new Notification(ValidUserId, "Başlık", "Mesaj", NotificationType.StatusChanged);

        // Assert
        Assert.Null(notification.WorkItemId);
    }

    [Fact]
    public void Constructor_NewNotification_IsUnread()
    {
        // Act
        var notification = CreateNotification();

        // Assert
        Assert.False(notification.IsRead);
        Assert.Null(notification.ReadAtUtc);
    }

    [Fact]
    public void Constructor_WithSurroundingWhitespace_TrimsTitleAndMessage()
    {
        // Act
        var notification = new Notification(ValidUserId, "  Başlık  ", "\t Mesaj \n", NotificationType.DueSoon);

        // Assert
        Assert.Equal("Başlık", notification.Title);
        Assert.Equal("Mesaj", notification.Message);
    }

    [Fact]
    public void Constructor_WithEmptyUserId_ThrowsArgumentException()
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(
            () => new Notification(Guid.Empty, "Başlık", "Mesaj", NotificationType.DueSoon));

        // Assert
        Assert.Equal("userId", exception.ParamName);
    }

    [Fact]
    public void Constructor_WithEmptyWorkItemId_ThrowsArgumentException()
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(
            () => new Notification(ValidUserId, "Başlık", "Mesaj", NotificationType.DueSoon, Guid.Empty));

        // Assert
        Assert.Equal("workItemId", exception.ParamName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithEmptyTitle_ThrowsArgumentException(string title)
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(
            () => new Notification(ValidUserId, title, "Mesaj", NotificationType.DueSoon));

        // Assert
        Assert.Equal("title", exception.ParamName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithEmptyMessage_ThrowsArgumentException(string message)
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(
            () => new Notification(ValidUserId, "Başlık", message, NotificationType.DueSoon));

        // Assert
        Assert.Equal("message", exception.ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    [InlineData(99)]
    public void Constructor_WithUndefinedType_ThrowsArgumentOutOfRangeException(int type)
    {
        // Act
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => new Notification(ValidUserId, "Başlık", "Mesaj", (NotificationType)type));

        // Assert
        Assert.Equal("type", exception.ParamName);
    }

    [Theory]
    [InlineData(NotificationType.DueSoon)]
    [InlineData(NotificationType.Overdue)]
    [InlineData(NotificationType.StatusChanged)]
    public void Constructor_WithEachDefinedType_AcceptsType(NotificationType type)
    {
        // Act
        var notification = new Notification(ValidUserId, "Başlık", "Mesaj", type);

        // Assert
        Assert.Equal(type, notification.Type);
    }

    // Read state

    [Fact]
    public void MarkAsRead_OnUnreadNotification_SetsReadAtUtc()
    {
        // Arrange
        var notification = CreateNotification();
        var before = DateTime.UtcNow;

        // Act
        notification.MarkAsRead();
        var after = DateTime.UtcNow;

        // Assert
        Assert.True(notification.IsRead);
        Assert.NotNull(notification.ReadAtUtc);
        Assert.InRange(notification.ReadAtUtc.Value, before, after);
        Assert.Equal(DateTimeKind.Utc, notification.ReadAtUtc.Value.Kind);
    }

    [Fact]
    public void MarkAsRead_CalledTwice_KeepsOriginalReadAtUtc()
    {
        // Arrange
        var notification = CreateNotification();
        notification.MarkAsRead();
        var firstReadAt = notification.ReadAtUtc;

        // Act
        notification.MarkAsRead();

        // Assert
        Assert.True(notification.IsRead);
        Assert.Equal(firstReadAt, notification.ReadAtUtc);
    }

    [Fact]
    public void MarkAsUnread_OnReadNotification_ClearsReadAtUtc()
    {
        // Arrange
        var notification = CreateNotification();
        notification.MarkAsRead();

        // Act
        notification.MarkAsUnread();

        // Assert
        Assert.False(notification.IsRead);
        Assert.Null(notification.ReadAtUtc);
    }

    [Fact]
    public void MarkAsUnread_OnUnreadNotification_RemainsUnread()
    {
        // Arrange
        var notification = CreateNotification();

        // Act
        notification.MarkAsUnread();

        // Assert
        Assert.False(notification.IsRead);
        Assert.Null(notification.ReadAtUtc);
    }

    [Fact]
    public void MarkAsRead_AfterMarkAsUnread_SetsNewReadAtUtc()
    {
        // Arrange
        var notification = CreateNotification();
        notification.MarkAsRead();
        notification.MarkAsUnread();
        var before = DateTime.UtcNow;

        // Act
        notification.MarkAsRead();
        var after = DateTime.UtcNow;

        // Assert
        Assert.True(notification.IsRead);
        Assert.InRange(notification.ReadAtUtc!.Value, before, after);
    }

    // Deadline reminders

    private static readonly DateTime ReminderDue = new(2027, 3, 10, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Constructor_WithoutReminderDate_LeavesReminderDueAtUtcNull()
    {
        // Act
        var notification = CreateNotification();

        // Assert
        Assert.Null(notification.ReminderDueAtUtc);
    }

    [Fact]
    public void Constructor_WithReminderDateAndWorkItem_SetsReminderDueAtUtc()
    {
        // Act
        var notification = new Notification(
            ValidUserId, "Başlık", "Mesaj", NotificationType.DueSoon, ValidWorkItemId, ReminderDue);

        // Assert
        Assert.Equal(ReminderDue, notification.ReminderDueAtUtc);
        Assert.Equal(DateTimeKind.Utc, notification.ReminderDueAtUtc!.Value.Kind);
    }

    [Fact]
    public void Constructor_WithReminderDateButNoWorkItem_ThrowsArgumentException()
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(() => new Notification(
            ValidUserId, "Başlık", "Mesaj", NotificationType.DueSoon, workItemId: null, reminderDueAtUtc: ReminderDue));

        // Assert
        Assert.Equal("workItemId", exception.ParamName);
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void Constructor_WithNonUtcReminderDate_ThrowsArgumentException(DateTimeKind kind)
    {
        // Arrange
        var reminderDue = DateTime.SpecifyKind(ReminderDue, kind);

        // Act
        var exception = Assert.Throws<ArgumentException>(() => new Notification(
            ValidUserId, "Başlık", "Mesaj", NotificationType.DueSoon, ValidWorkItemId, reminderDue));

        // Assert
        Assert.Equal("reminderDueAtUtc", exception.ParamName);
    }

    [Theory]
    [InlineData(NotificationType.DueSoon)]
    [InlineData(NotificationType.Overdue)]
    public void CreateDeadlineReminder_WithValidArguments_CreatesUnreadReminder(NotificationType type)
    {
        // Act
        var notification = Notification.CreateDeadlineReminder(
            ValidUserId, ValidWorkItemId, type, ReminderDue, "  Başlık ", " Mesaj ");

        // Assert
        Assert.Equal(ValidUserId, notification.UserId);
        Assert.Equal(ValidWorkItemId, notification.WorkItemId);
        Assert.Equal(type, notification.Type);
        Assert.Equal(ReminderDue, notification.ReminderDueAtUtc);
        Assert.Equal("Başlık", notification.Title);
        Assert.Equal("Mesaj", notification.Message);
        Assert.False(notification.IsRead);
    }

    [Theory]
    [InlineData(NotificationType.StatusChanged)]
    [InlineData((NotificationType)99)]
    public void CreateDeadlineReminder_WithNonDeadlineType_ThrowsArgumentOutOfRangeException(NotificationType type)
    {
        // Act
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => Notification.CreateDeadlineReminder(
            ValidUserId, ValidWorkItemId, type, ReminderDue, "Başlık", "Mesaj"));

        // Assert
        Assert.Equal("type", exception.ParamName);
    }

    [Fact]
    public void CreateDeadlineReminder_WithEmptyWorkItemId_ThrowsArgumentException()
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(() => Notification.CreateDeadlineReminder(
            ValidUserId, Guid.Empty, NotificationType.Overdue, ReminderDue, "Başlık", "Mesaj"));

        // Assert
        Assert.Equal("workItemId", exception.ParamName);
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void CreateDeadlineReminder_WithNonUtcDueDate_ThrowsArgumentException(DateTimeKind kind)
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(() => Notification.CreateDeadlineReminder(
            ValidUserId, ValidWorkItemId, NotificationType.Overdue, DateTime.SpecifyKind(ReminderDue, kind), "Başlık", "Mesaj"));

        // Assert
        Assert.Equal("dueAtUtc", exception.ParamName);
    }

    [Fact]
    public void CreateDeadlineReminder_WithEmptyUserOrText_UsesExistingValidation()
    {
        // Act & Assert
        Assert.Equal("userId", Assert.Throws<ArgumentException>(() => Notification.CreateDeadlineReminder(
            Guid.Empty, ValidWorkItemId, NotificationType.DueSoon, ReminderDue, "Başlık", "Mesaj")).ParamName);
        Assert.Equal("title", Assert.Throws<ArgumentException>(() => Notification.CreateDeadlineReminder(
            ValidUserId, ValidWorkItemId, NotificationType.DueSoon, ReminderDue, " ", "Mesaj")).ParamName);
        Assert.Equal("message", Assert.Throws<ArgumentException>(() => Notification.CreateDeadlineReminder(
            ValidUserId, ValidWorkItemId, NotificationType.DueSoon, ReminderDue, "Başlık", "")).ParamName);
    }

    [Fact]
    public void DeadlineReminder_ReadStateBehavesLikeOtherNotifications()
    {
        // Arrange
        var notification = Notification.CreateDeadlineReminder(
            ValidUserId, ValidWorkItemId, NotificationType.DueSoon, ReminderDue, "Başlık", "Mesaj");

        // Act
        notification.MarkAsRead();
        var firstReadAt = notification.ReadAtUtc;
        notification.MarkAsRead();

        // Assert
        Assert.True(notification.IsRead);
        Assert.Equal(firstReadAt, notification.ReadAtUtc);
        Assert.Equal(ReminderDue, notification.ReminderDueAtUtc);
    }
}
