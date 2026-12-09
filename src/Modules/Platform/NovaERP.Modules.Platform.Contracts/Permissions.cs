namespace NovaERP.Modules.Platform.Contracts;

/// <summary>
/// Catálogo de permisos del módulo Platform. Formato: módulo.recurso.acción.
/// Cada módulo declara los suyos; el rol de administrador del sistema los tiene todos.
/// </summary>
public static class PlatformPermissions
{
    public const string UsersRead = "platform.users.read";
    public const string UsersManage = "platform.users.manage";
    public const string RolesRead = "platform.roles.read";
    public const string RolesManage = "platform.roles.manage";
    public const string AuditRead = "platform.audit.read";
    public const string SettingsRead = "platform.settings.read";
    public const string SettingsManage = "platform.settings.manage";

    public static readonly IReadOnlyList<string> All =
        [UsersRead, UsersManage, RolesRead, RolesManage, AuditRead, SettingsRead, SettingsManage];
}
