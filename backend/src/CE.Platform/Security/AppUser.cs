namespace CE.Platform.Security;

public sealed class AppUser
{
    public Guid Id { get; set; }
    public string Login { get; set; } = "";
    public string FullName { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public int RowVersion { get; set; }
    public List<string> Roles { get; set; } = [];
    public List<Guid> CompanyIds { get; set; } = [];

    public bool IsNew => RowVersion == 0;
    public bool IsAdmin => Roles.Contains(Common.Permissions.Roles.Admin);
}
