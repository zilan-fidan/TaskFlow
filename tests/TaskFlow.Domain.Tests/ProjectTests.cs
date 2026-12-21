using TaskFlow.Domain.Entities;

namespace TaskFlow.Domain.Tests;

public class ProjectTests
{
    [Fact]
    public void Constructor_WithValidArguments_CreatesProject()
    {
        // Arrange
        var before = DateTime.UtcNow;

        // Act
        var project = new Project("TaskFlow", "Kanban uygulaması");
        var after = DateTime.UtcNow;

        // Assert
        Assert.NotEqual(Guid.Empty, project.Id);
        Assert.Equal("TaskFlow", project.Name);
        Assert.Equal("Kanban uygulaması", project.Description);
        Assert.InRange(project.CreatedAtUtc, before, after);
        Assert.Equal(DateTimeKind.Utc, project.CreatedAtUtc.Kind);
        Assert.Equal(project.CreatedAtUtc, project.UpdatedAtUtc);
    }

    [Fact]
    public void Constructor_WithoutDescription_SetsDescriptionToNull()
    {
        // Act
        var project = new Project("TaskFlow");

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
        var exception = Assert.Throws<ArgumentException>(() => new Project(name));

        // Assert
        Assert.Equal("name", exception.ParamName);
    }

    [Fact]
    public void Constructor_WithNullName_ThrowsArgumentException()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => new Project(null!));
    }

    [Fact]
    public void Constructor_WithSurroundingWhitespace_TrimsNameAndDescription()
    {
        // Act
        var project = new Project("  TaskFlow  ", "  Açıklama  ");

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
        var project = new Project("TaskFlow", description);

        // Assert
        Assert.Null(project.Description);
    }

    [Fact]
    public void Update_WithNewValues_UpdatesNameDescriptionAndTimestamp()
    {
        // Arrange
        var project = new Project("Eski ad", "Eski açıklama");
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
        var project = new Project("TaskFlow", "Açıklama");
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
        var project = new Project("TaskFlow", "Açıklama");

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
        var project = new Project("TaskFlow", "Açıklama");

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
        var project = new Project("TaskFlow", "Açıklama");
        var updatedAt = project.UpdatedAtUtc;

        // Act
        project.Update("  TaskFlow ", " Açıklama ");

        // Assert
        Assert.Equal(updatedAt, project.UpdatedAtUtc);
    }
}
