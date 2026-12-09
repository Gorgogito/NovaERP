namespace NovaERP.Modules.Platform.Contracts;

/// <summary>Contrato público del módulo Platform: lo único que otros módulos pueden conocer.</summary>
public sealed record PlatformInfo(string Module, string Version);
