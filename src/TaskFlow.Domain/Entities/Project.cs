namespace TaskFlow.Domain.Entities;

public class Project
{
    /// <summary>Kırpılmış proje adının en fazla uzunluğu (UTF-16 karakter).</summary>
    public const int MaxNameLength = 100;

    /// <summary>Kırpılmış proje açıklamasının en fazla uzunluğu (UTF-16 karakter).</summary>
    public const int MaxDescriptionLength = 2000;

    public Guid Id { get; private set; }
    public Guid OwnerId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }

    // EF Core materialization.
    private Project()
    {
    }

    public Project(Guid ownerId, string name, string? description = null)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("Proje sahibi kimliği boş olamaz.", nameof(ownerId));
        }

        Id = Guid.CreateVersion7();
        OwnerId = ownerId;
        Name = NormalizeName(name);
        Description = NormalizeDescription(description);
        CreatedAtUtc = DateTime.UtcNow;
        UpdatedAtUtc = CreatedAtUtc;
    }

    public void Update(string name, string? description)
    {
        var normalizedName = NormalizeName(name);
        var normalizedDescription = NormalizeDescription(description);

        if (normalizedName == Name && normalizedDescription == Description)
        {
            return;
        }

        Name = normalizedName;
        Description = normalizedDescription;
        Touch();
    }

    public void Rename(string name) => Update(name, Description);

    public void ChangeDescription(string? description) => Update(Name, description);

    private void Touch() => UpdatedAtUtc = DateTime.UtcNow;

    private static string NormalizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Proje adı boş olamaz.", nameof(name));
        }

        var normalizedName = name.Trim();
        if (normalizedName.Length > MaxNameLength)
        {
            throw new ArgumentException($"Proje adı en fazla {MaxNameLength} karakter olabilir.", nameof(name));
        }

        return normalizedName;
    }

    private static string? NormalizeDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }

        var normalizedDescription = description.Trim();
        if (normalizedDescription.Length > MaxDescriptionLength)
        {
            throw new ArgumentException(
                $"Proje açıklaması en fazla {MaxDescriptionLength} karakter olabilir.",
                nameof(description));
        }

        return normalizedDescription;
    }
}
