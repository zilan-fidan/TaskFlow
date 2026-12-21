using TaskFlow.Domain.Entities;

namespace TaskFlow.Domain.Tests;

public class ProjectTests
{
    private static readonly Guid OwnerId = Guid.CreateVersion7();

    [Fact]
    public void Constructor_WithValidArguments_CreatesProject()
    {
        // Arrange
        var before = DateTime.UtcNow;

        // Act
        var project = new Project(OwnerId, "TaskFlow", "Kanban uygulaması");
        var after = DateTime.UtcNow;

        // Assert
        Assert.NotEqual(Guid.Empty, project.Id);
        Assert.Equal(OwnerId, project.OwnerId);
        Assert.Equal("TaskFlow", project.Name);
        Assert.Equal("Kanban uygulaması", project.Description);
        Assert.InRange(project.CreatedAtUtc, before, after);
        Assert.Equal(DateTimeKind.Utc, project.CreatedAtUtc.Kind);
        Assert.Equal(project.CreatedAtUtc, project.UpdatedAtUtc);
    }

    [Fact]
    public void Constructor_WithEmptyOwnerId_ThrowsArgumentException()
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(() => new Project(Guid.Empty, "TaskFlow"));

        // Assert
        Assert.Equal("ownerId", exception.ParamName);
    }

    [Fact]
    public void Update_DoesNotChangeOwnerId()
    {
        // Arrange
        var project = new Project(OwnerId, "TaskFlow");

        // Act
        project.Update("Yeni ad", "Yeni açıklama");

        // Assert
        Assert.Equal(OwnerId, project.OwnerId);
    }

    [Fact]
    public void Constructor_WithoutDescription_SetsDescriptionToNull()
    {
        // Act
        var project = new Project(OwnerId, "TaskFlow");

        // Assert
        Assert.Null(project.Description);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   \t\n")]
    public void Constructor_WithEmptyOrWhitespaceName_ThrowsArgumentException(string name)
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(() => new Project(OwnerId, name));

        // Assert
        Assert.Equal("name", exception.ParamName);
    }

    [Fact]
    public void Constructor_WithNullName_ThrowsArgumentException()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => new Project(OwnerId, null!));
    }

    [Fact]
    public void Constructor_WithSurroundingWhitespace_TrimsNameAndDescription()
    {
        // Act
        var project = new Project(OwnerId, "  TaskFlow  ", "  Açıklama  ");

        // Assert
        Assert.Equal("TaskFlow", project.Name);
        Assert.Equal("Açıklama", project.Description);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithWhitespaceDescription_SetsDescriptionToNull(string description)
    {
        // Act
        var project = new Project(OwnerId, "TaskFlow", description);

        // Assert
        Assert.Null(project.Description);
    }

    [Fact]
    public void Update_WithNewValues_UpdatesNameDescriptionAndTimestamp()
    {
        // Arrange
        var project = new Project(OwnerId, "Eski ad", "Eski açıklama");
        var createdAt = project.CreatedAtUtc;
        var before = DateTime.UtcNow;

        // Act
        project.Update("  Yeni ad ", " Yeni açıklama  ");
        var after = DateTime.UtcNow;

        // Assert
        Assert.Equal("Yeni ad", project.Name);
        Assert.Equal("Yeni açıklama", project.Description);
        Assert.Equal(createdAt, project.CreatedAtUtc);
        Assert.InRange(project.UpdatedAtUtc, before, after);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Update_WithEmptyName_ThrowsAndKeepsOriginalValues(string name)
    {
        // Arrange
        var project = new Project(OwnerId, "TaskFlow", "Açıklama");
        var updatedAt = project.UpdatedAtUtc;

        // Act
        Assert.Throws<ArgumentException>(() => project.Update(name, "Başka"));

        // Assert
        Assert.Equal("TaskFlow", project.Name);
        Assert.Equal("Açıklama", project.Description);
        Assert.Equal(updatedAt, project.UpdatedAtUtc);
    }

    [Fact]
    public void Rename_WithNewName_ChangesOnlyName()
    {
        // Arrange
        var project = new Project(OwnerId, "TaskFlow", "Açıklama");

        // Act
        project.Rename(" Yeni ad ");

        // Assert
        Assert.Equal("Yeni ad", project.Name);
        Assert.Equal("Açıklama", project.Description);
    }

    [Fact]
    public void ChangeDescription_WithWhitespace_ClearsDescription()
    {
        // Arrange
        var project = new Project(OwnerId, "TaskFlow", "Açıklama");

        // Act
        project.ChangeDescription("   ");

        // Assert
        Assert.Equal("TaskFlow", project.Name);
        Assert.Null(project.Description);
    }

    [Fact]
    public void Update_WithSameValues_DoesNotChangeUpdatedAtUtc()
    {
        // Arrange
        var project = new Project(OwnerId, "TaskFlow", "Açıklama");
        var updatedAt = project.UpdatedAtUtc;

        // Act
        project.Update("  TaskFlow ", " Açıklama ");

        // Assert
        Assert.Equal(updatedAt, project.UpdatedAtUtc);
    }

    // Length limits

    [Fact]
    public void Constructor_WithMaximumLengthNameAndDescription_Succeeds()
    {
        // Arrange
        var name = new string('a', Project.MaxNameLength);
        var description = new string('b', Project.MaxDescriptionLength);

        // Act
        var project = new Project(OwnerId, name, description);

        // Assert
        Assert.Equal(100, Project.MaxNameLength);
        Assert.Equal(2000, Project.MaxDescriptionLength);
        Assert.Equal(name, project.Name);
        Assert.Equal(description, project.Description);
    }

    [Fact]
    public void Constructor_WithTooLongName_ThrowsArgumentException()
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(
            () => new Project(OwnerId, new string('a', Project.MaxNameLength + 1)));

        // Assert
        Assert.Equal("name", exception.ParamName);
    }

    [Fact]
    public void Constructor_WithTooLongDescription_ThrowsArgumentException()
    {
        // Act
        var exception = Assert.Throws<ArgumentException>(
            () => new Project(OwnerId, "TaskFlow", new string('b', Project.MaxDescriptionLength + 1)));

        // Assert
        Assert.Equal("description", exception.ParamName);
    }

    [Fact]
    public void Constructor_MeasuresLengthAfterTrimming()
    {
        // Arrange
        var name = "   " + new string('a', Project.MaxNameLength) + "   ";
        var description = "  " + new string('b', Project.MaxDescriptionLength) + "  ";

        // Act
        var project = new Project(OwnerId, name, description);

        // Assert
        Assert.Equal(Project.MaxNameLength, project.Name.Length);
        Assert.Equal(Project.MaxDescriptionLength, project.Description!.Length);
    }

    [Fact]
    public void Update_WithTooLongName_ThrowsAndKeepsAllValues()
    {
        // Arrange
        var project = new Project(OwnerId, "TaskFlow", "Açıklama");
        var updatedAt = project.UpdatedAtUtc;

        // Act
        Assert.Throws<ArgumentException>(
            () => project.Update(new string('a', Project.MaxNameLength + 1), "Yeni açıklama"));

        // Assert
        Assert.Equal("TaskFlow", project.Name);
        Assert.Equal("Açıklama", project.Description);
        Assert.Equal(updatedAt, project.UpdatedAtUtc);
    }

    [Fact]
    public void Update_WithValidNameButTooLongDescription_ThrowsAndKeepsAllValues()
    {
        // Arrange
        var project = new Project(OwnerId, "TaskFlow", "Açıklama");
        var updatedAt = project.UpdatedAtUtc;

        // Act
        var exception = Assert.Throws<ArgumentException>(
            () => project.Update("Yeni ad", new string('b', Project.MaxDescriptionLength + 1)));

        // Assert
        Assert.Equal("description", exception.ParamName);
        Assert.Equal("TaskFlow", project.Name);
        Assert.Equal("Açıklama", project.Description);
        Assert.Equal(updatedAt, project.UpdatedAtUtc);
    }

    [Fact]
    public void Rename_WithTooLongName_ThrowsAndKeepsName()
    {
        // Arrange
        var project = new Project(OwnerId, "TaskFlow");

        // Act
        Assert.Throws<ArgumentException>(() => project.Rename(new string('a', Project.MaxNameLength + 1)));

        // Assert
        Assert.Equal("TaskFlow", project.Name);
    }

    [Fact]
    public void ChangeDescription_WithTooLongDescription_ThrowsAndKeepsDescription()
    {
        // Arrange
        var project = new Project(OwnerId, "TaskFlow", "Açıklama");

        // Act
        Assert.Throws<ArgumentException>(
            () => project.ChangeDescription(new string('b', Project.MaxDescriptionLength + 1)));

        // Assert
        Assert.Equal("Açıklama", project.Description);
    }
}
