namespace TaskFlow.Desktop.Forms;

/// <summary>Proje seçim listelerinde kullanılan öğe; kimlik kullanıcıya gösterilmez.</summary>
public sealed record ProjectOption(Guid Id, string Name)
{
    public override string ToString() => Name;
}
