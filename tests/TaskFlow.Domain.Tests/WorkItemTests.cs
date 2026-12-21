using TaskFlow.Domain.Entities;
using TaskFlow.Domain.Enums;

namespace TaskFlow.Domain.Tests;

public class WorkItemTests
{
    private static readonly Guid ValidProjectId = Guid.CreateVersion7();

    private static WorkItem CreateWorkItem(
        WorkItemPriority priority = WorkItemPriority.Medium,
        DateTime? dueAtUtc = null,
        int position = 0) =>
        new(ValidProjectId, "Görev", "Açıklama", priority, dueAtUtc, position);

    // Constructor

    [Fact]
    public void Constructor_WithValidArguments_CreatesWorkItem()
    {
        // Arrange
        var dueAtUtc = new DateTime(2027, 1, 15, 9, 0, 0, DateTimeKind.Utc);
        var before = DateTime.UtcNow;

        // Act
        var item = new WorkItem(ValidProjectId, "  Görev  ", "  Açıklama ", WorkItemPriority.High, dueAtUtc, 3);
        var after = DateTime.UtcNow;

        // Assert
        Assert.NotEqual(Guid.Empty, item.Id);
        Assert.Equal(ValidProjectId, item.ProjectId);
        Assert.Equal("Görev", item.Title);
        Assert.Equal("Açıklama", item.Description);
        Assert.Equal(WorkItemPriority.High, item.Priority);
        Assert.Equal(dueAtUtc, item.DueAtUtc);
        Assert.Equal(3, item.Position);
        Assert.InRange(item.CreatedAtUtc, before, after);
        Assert.Equal(item.CreatedAtUtc, item.UpdatedAtUtc);
        Assert.Null(item.CompletedAtUtc);
    }

    [Fact]
    public void Constructor_WithOnlyRequiredArguments_UsesDefaults()
    {
        // Act
        var item = new WorkItem(ValidProjectId, "Görev");

        // Assert
        Assert.Null(item.Description);
        Assert.Equal(WorkItemPriority.Medium, item.Priority);
        Assert.Null(item.DueAtUtc);
        Assert.Equal(0, item.Position);
    }

    [Fact]
    public void Constructor_NewWorkItem_HasTodoStatus()
    {
        // Act
        var item = CreateWorkItem();

        // Assert
        Assert.Equal(WorkItemStatus.Todo, item.Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("  \t ")]
    public void Constructor_WithEmptyTitle_ThrowsArgumentException(string title)
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(() => new WorkItem(ValidProjectId, title));

        // Assert
        Assert.Equal("title", exception.ParamName);
    }

    [Fact]
    public void Constructor_WithEmptyProjectId_ThrowsArgumentException()
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(() => new WorkItem(Guid.Empty, "Görev"));

        // Assert
        Assert.Equal("projectId", exception.ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Constructor_WithNegativePosition_ThrowsArgumentOutOfRangeException(int position)
    {
        // Act
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => CreateWorkItem(position: position));

        // Assert
        Assert.Equal("position", exception.ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    [InlineData(99)]
    public void Constructor_WithUndefinedPriority_ThrowsArgumentOutOfRangeException(int priority)
    {
        // Act
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => CreateWorkItem(priority: (WorkItemPriority)priority));

        // Assert
        Assert.Equal("priority", exception.ParamName);
    }

    // Status

    [Fact]
    public void ChangeStatus_ToInProgress_ChangesStatusWithoutCompletionDate()
    {
        // Arrange
        var item = CreateWorkItem();
        var before = DateTime.UtcNow;

        // Act
        item.ChangeStatus(WorkItemStatus.InProgress);
        var after = DateTime.UtcNow;

        // Assert
        Assert.Equal(WorkItemStatus.InProgress, item.Status);
        Assert.Null(item.CompletedAtUtc);
        Assert.InRange(item.UpdatedAtUtc, before, after);
    }

    [Fact]
    public void Start_SetsStatusToInProgress()
    {
        // Arrange
        var item = CreateWorkItem();

        // Act
        item.Start();

        // Assert
        Assert.Equal(WorkItemStatus.InProgress, item.Status);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void ChangeStatus_WithUndefinedStatus_ThrowsAndKeepsStatus(int status)
    {
        // Arrange
        var item = CreateWorkItem();

        // Act
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => item.ChangeStatus((WorkItemStatus)status));

        // Assert
        Assert.Equal("status", exception.ParamName);
        Assert.Equal(WorkItemStatus.Todo, item.Status);
    }

    [Fact]
    public void Complete_SetsStatusToDoneAndCompletedAtUtc()
    {
        // Arrange
        var item = CreateWorkItem();
        var before = DateTime.UtcNow;

        // Act
        item.Complete();
        var after = DateTime.UtcNow;

        // Assert
        Assert.Equal(WorkItemStatus.Done, item.Status);
        Assert.NotNull(item.CompletedAtUtc);
        Assert.InRange(item.CompletedAtUtc.Value, before, after);
        Assert.Equal(DateTimeKind.Utc, item.CompletedAtUtc.Value.Kind);
        Assert.Equal(item.CompletedAtUtc, item.UpdatedAtUtc);
    }

    [Fact]
    public void Reopen_AfterComplete_ClearsCompletedAtUtc()
    {
        // Arrange
        var item = CreateWorkItem();
        item.Complete();

        // Act
        item.Reopen();

        // Assert
        Assert.Equal(WorkItemStatus.Todo, item.Status);
        Assert.Null(item.CompletedAtUtc);
    }

    [Fact]
    public void ChangeStatus_FromDoneToInProgress_ClearsCompletedAtUtc()
    {
        // Arrange
        var item = CreateWorkItem();
        item.Complete();

        // Act
        item.ChangeStatus(WorkItemStatus.InProgress);

        // Assert
        Assert.Equal(WorkItemStatus.InProgress, item.Status);
        Assert.Null(item.CompletedAtUtc);
    }

    // Priority and position

    [Fact]
    public void ChangePriority_WithNewPriority_ChangesPriority()
    {
        // Arrange
        var item = CreateWorkItem(priority: WorkItemPriority.Low);
        var before = DateTime.UtcNow;

        // Act
        item.ChangePriority(WorkItemPriority.High);
        var after = DateTime.UtcNow;

        // Assert
        Assert.Equal(WorkItemPriority.High, item.Priority);
        Assert.InRange(item.UpdatedAtUtc, before, after);
    }

    [Fact]
    public void ChangePriority_WithUndefinedPriority_ThrowsAndKeepsPriority()
    {
        // Arrange
        var item = CreateWorkItem(priority: WorkItemPriority.Low);

        // Act
        Assert.Throws<ArgumentOutOfRangeException>(() => item.ChangePriority((WorkItemPriority)42));

        // Assert
        Assert.Equal(WorkItemPriority.Low, item.Priority);
    }

    [Fact]
    public void MoveTo_WithValidPosition_ChangesPosition()
    {
        // Arrange
        var item = CreateWorkItem(position: 0);
        var before = DateTime.UtcNow;

        // Act
        item.MoveTo(5);
        var after = DateTime.UtcNow;

        // Assert
        Assert.Equal(5, item.Position);
        Assert.InRange(item.UpdatedAtUtc, before, after);
    }

    [Fact]
    public void MoveTo_WithNegativePosition_ThrowsAndKeepsPosition()
    {
        // Arrange
        var item = CreateWorkItem(position: 2);

        // Act
        Assert.Throws<ArgumentOutOfRangeException>(() => item.MoveTo(-1));

        // Assert
        Assert.Equal(2, item.Position);
    }

    // Details

    [Fact]
    public void UpdateDetails_WithNewValues_TrimsAndUpdatesFields()
    {
        // Arrange
        var item = CreateWorkItem();
        var dueAtUtc = new DateTime(2027, 3, 1, 12, 0, 0, DateTimeKind.Utc);

        // Act
        item.UpdateDetails("  Yeni başlık ", "   ", dueAtUtc);

        // Assert
        Assert.Equal("Yeni başlık", item.Title);
        Assert.Null(item.Description);
        Assert.Equal(dueAtUtc, item.DueAtUtc);
    }

    [Fact]
    public void UpdateDetails_WithEmptyTitle_ThrowsAndKeepsTitle()
    {
        // Arrange
        var item = CreateWorkItem();

        // Act
        Assert.Throws<ArgumentException>(() => item.UpdateDetails(" ", null, null));

        // Assert
        Assert.Equal("Görev", item.Title);
    }

    // Due date kinds

    [Fact]
    public void Constructor_WithUtcDueDate_KeepsValueUnchanged()
    {
        // Arrange
        var dueAtUtc = new DateTime(2027, 1, 15, 9, 30, 0, DateTimeKind.Utc);

        // Act
        var item = CreateWorkItem(dueAtUtc: dueAtUtc);

        // Assert
        Assert.Equal(dueAtUtc, item.DueAtUtc);
        Assert.Equal(DateTimeKind.Utc, item.DueAtUtc!.Value.Kind);
    }

    [Fact]
    public void Constructor_WithLocalDueDate_ConvertsToUtc()
    {
        // Arrange
        var dueAtLocal = new DateTime(2027, 1, 15, 9, 30, 0, DateTimeKind.Local);
        var expected = dueAtLocal.ToUniversalTime();

        // Act
        var item = CreateWorkItem(dueAtUtc: dueAtLocal);

        // Assert
        Assert.Equal(expected, item.DueAtUtc);
        Assert.Equal(DateTimeKind.Utc, item.DueAtUtc!.Value.Kind);
    }

    [Fact]
    public void Constructor_WithUnspecifiedDueDate_ThrowsArgumentException()
    {
        // Arrange
        var dueAt = new DateTime(2027, 1, 15, 9, 30, 0, DateTimeKind.Unspecified);

        // Act
        var exception = Assert.Throws<ArgumentException>(() => CreateWorkItem(dueAtUtc: dueAt));

        // Assert
        Assert.Equal("dueAtUtc", exception.ParamName);
    }

    [Fact]
    public void Constructor_WithNullDueDate_LeavesDueDateEmpty()
    {
        // Act
        var item = CreateWorkItem(dueAtUtc: null);

        // Assert
        Assert.Null(item.DueAtUtc);
    }

    [Fact]
    public void ChangeDueDate_WithLocalDate_ConvertsToUtc()
    {
        // Arrange
        var item = CreateWorkItem();
        var dueAtLocal = new DateTime(2027, 6, 1, 18, 0, 0, DateTimeKind.Local);

        // Act
        item.ChangeDueDate(dueAtLocal);

        // Assert
        Assert.Equal(dueAtLocal.ToUniversalTime(), item.DueAtUtc);
        Assert.Equal(DateTimeKind.Utc, item.DueAtUtc!.Value.Kind);
    }

    [Fact]
    public void ChangeDueDate_WithUnspecifiedDate_ThrowsAndKeepsDueDate()
    {
        // Arrange
        var original = new DateTime(2027, 1, 15, 9, 0, 0, DateTimeKind.Utc);
        var item = CreateWorkItem(dueAtUtc: original);
        var unspecified = new DateTime(2027, 2, 1, 9, 0, 0, DateTimeKind.Unspecified);

        // Act
        var exception = Assert.Throws<ArgumentException>(() => item.ChangeDueDate(unspecified));

        // Assert
        Assert.Equal("dueAtUtc", exception.ParamName);
        Assert.Equal(original, item.DueAtUtc);
    }

    [Fact]
    public void ChangeDueDate_WithNull_ClearsDueDate()
    {
        // Arrange
        var item = CreateWorkItem(dueAtUtc: new DateTime(2027, 1, 15, 9, 0, 0, DateTimeKind.Utc));

        // Act
        item.ChangeDueDate(null);

        // Assert
        Assert.Null(item.DueAtUtc);
    }

    // No-op updates

    [Fact]
    public void UpdateDetails_WithSameValues_DoesNotChangeUpdatedAtUtc()
    {
        // Arrange
        var dueAtUtc = new DateTime(2027, 1, 15, 9, 0, 0, DateTimeKind.Utc);
        var item = CreateWorkItem(dueAtUtc: dueAtUtc);
        var updatedAt = item.UpdatedAtUtc;

        // Act
        item.UpdateDetails("  Görev ", " Açıklama ", dueAtUtc);

        // Assert
        Assert.Equal(updatedAt, item.UpdatedAtUtc);
    }

    [Fact]
    public void ChangeStatus_WithSameStatus_DoesNotChangeUpdatedAtUtcOrCompletedAtUtc()
    {
        // Arrange
        var item = CreateWorkItem();
        item.Complete();
        var updatedAt = item.UpdatedAtUtc;
        var completedAt = item.CompletedAtUtc;

        // Act
        item.Complete();

        // Assert
        Assert.Equal(updatedAt, item.UpdatedAtUtc);
        Assert.Equal(completedAt, item.CompletedAtUtc);
    }

    [Fact]
    public void ChangePriority_WithSamePriority_DoesNotChangeUpdatedAtUtc()
    {
        // Arrange
        var item = CreateWorkItem(priority: WorkItemPriority.High);
        var updatedAt = item.UpdatedAtUtc;

        // Act
        item.ChangePriority(WorkItemPriority.High);

        // Assert
        Assert.Equal(updatedAt, item.UpdatedAtUtc);
    }

    [Fact]
    public void MoveTo_WithSamePosition_DoesNotChangeUpdatedAtUtc()
    {
        // Arrange
        var item = CreateWorkItem(position: 4);
        var updatedAt = item.UpdatedAtUtc;

        // Act
        item.MoveTo(4);

        // Assert
        Assert.Equal(updatedAt, item.UpdatedAtUtc);
    }

    // Text length limits

    [Fact]
    public void Constructor_WithMaximumLengthTitleAndDescription_Succeeds()
    {
        // Arrange
        var title = new string('a', WorkItem.MaxTitleLength);
        var description = new string('b', WorkItem.MaxDescriptionLength);

        // Act
        var item = new WorkItem(ValidProjectId, title, description);

        // Assert
        Assert.Equal(150, WorkItem.MaxTitleLength);
        Assert.Equal(4000, WorkItem.MaxDescriptionLength);
        Assert.Equal(title, item.Title);
        Assert.Equal(description, item.Description);
    }

    [Fact]
    public void Constructor_WithTooLongTitle_ThrowsArgumentException()
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(
            () => new WorkItem(ValidProjectId, new string('a', WorkItem.MaxTitleLength + 1)));

        // Assert
        Assert.Equal("title", exception.ParamName);
    }

    [Fact]
    public void Constructor_WithTooLongDescription_ThrowsArgumentException()
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(
            () => new WorkItem(ValidProjectId, "Görev", new string('b', WorkItem.MaxDescriptionLength + 1)));

        // Assert
        Assert.Equal("description", exception.ParamName);
    }

    [Fact]
    public void Constructor_MeasuresTextLengthAfterTrimming()
    {
        // Arrange
        var title = "  " + new string('a', WorkItem.MaxTitleLength) + "  ";
        var description = "   " + new string('b', WorkItem.MaxDescriptionLength) + "   ";

        // Act
        var item = new WorkItem(ValidProjectId, title, description);

        // Assert
        Assert.Equal(WorkItem.MaxTitleLength, item.Title.Length);
        Assert.Equal(WorkItem.MaxDescriptionLength, item.Description!.Length);
    }

    [Fact]
    public void UpdateDetails_WithTooLongTitle_ThrowsAndKeepsAllValues()
    {
        // Arrange
        var dueAtUtc = new DateTime(2027, 1, 15, 9, 0, 0, DateTimeKind.Utc);
        var item = CreateWorkItem(dueAtUtc: dueAtUtc);
        var updatedAt = item.UpdatedAtUtc;

        // Act
        var exception = Assert.Throws<ArgumentException>(() => item.UpdateDetails(
            new string('a', WorkItem.MaxTitleLength + 1),
            "Yeni açıklama",
            dueAtUtc.AddDays(1)));

        // Assert
        Assert.Equal("title", exception.ParamName);
        Assert.Equal("Görev", item.Title);
        Assert.Equal("Açıklama", item.Description);
        Assert.Equal(dueAtUtc, item.DueAtUtc);
        Assert.Equal(updatedAt, item.UpdatedAtUtc);
    }

    [Fact]
    public void UpdateDetails_WithValidTitleButTooLongDescription_ThrowsAndKeepsAllValues()
    {
        // Arrange
        var dueAtUtc = new DateTime(2027, 1, 15, 9, 0, 0, DateTimeKind.Utc);
        var item = CreateWorkItem(dueAtUtc: dueAtUtc);
        var updatedAt = item.UpdatedAtUtc;

        // Act
        var exception = Assert.Throws<ArgumentException>(() => item.UpdateDetails(
            "Yeni başlık",
            new string('b', WorkItem.MaxDescriptionLength + 1),
            null));

        // Assert
        Assert.Equal("description", exception.ParamName);
        Assert.Equal("Görev", item.Title);
        Assert.Equal("Açıklama", item.Description);
        Assert.Equal(dueAtUtc, item.DueAtUtc);
        Assert.Equal(updatedAt, item.UpdatedAtUtc);
    }
}
