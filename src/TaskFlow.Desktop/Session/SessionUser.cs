namespace TaskFlow.Desktop.Session;

/// <summary>Oturumdaki kullanıcının bellekte tutulan bilgileri: yalnızca kimlik, görünen ad ve e-posta.</summary>
public sealed record SessionUser(Guid Id, string DisplayName, string Email);
