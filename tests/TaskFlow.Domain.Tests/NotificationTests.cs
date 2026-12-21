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
}
