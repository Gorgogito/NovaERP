using System.Reflection;

namespace NovaERP.BuildingBlocks;

/// <summary>Scripts SQL de un módulo que se aplican a la base de CADA cliente (al aprovisionar y al arrancar).</summary>
public sealed record TenantMigrationSet(string Module, Assembly Assembly, string ResourcePrefix);

/// <summary>Permisos que un módulo agrega al catálogo (el rol administrador los recibe todos).</summary>
public sealed record ModulePermissions(string Module, IReadOnlyList<string> Permissions);
