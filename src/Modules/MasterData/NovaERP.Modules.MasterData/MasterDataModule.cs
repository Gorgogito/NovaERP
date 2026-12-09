using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.MasterData.Contracts;

namespace NovaERP.Modules.MasterData;

/// <summary>Datos maestros: socios de negocio (clientes/proveedores), artículos y unidades de medida.</summary>
public sealed class MasterDataModule : IModule
{
    public string Name => "MasterData";

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new TenantMigrationSet("masterdata", typeof(MasterDataModule).Assembly, "NovaERP.Modules.MasterData.Migrations.Tenant"));
        services.AddSingleton(new ModulePermissions(Name, MasterDataPermissions.All));
        services.AddSingleton<IPartnerLookup, PartnerLookup>();
        services.AddSingleton<IItemLookup, ItemLookup>();
        var policies = services.AddAuthorizationBuilder();
        foreach (var p in MasterDataPermissions.All)
            policies.AddPolicy(p, policy => policy.RequireAuthenticatedUser().RequireClaim("perm", p));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => Endpoints.Map(endpoints);
}

internal sealed class PartnerLookup : IPartnerLookup
{
    public async Task<string?> ActiveNameAsync(System.Data.Common.DbConnection connection, Guid partnerId, CancellationToken ct = default)
    {
        await using var cmd = new Npgsql.NpgsqlCommand("select legal_name from masterdata.partners where id = @id and is_active", (Npgsql.NpgsqlConnection)connection);
        cmd.Parameters.AddWithValue("id", partnerId);
        return (string?)await cmd.ExecuteScalarAsync(ct);
    }
}

internal sealed class ItemLookup : IItemLookup
{
    public async Task<IReadOnlyDictionary<Guid, ItemInfo>> FindAsync(System.Data.Common.DbConnection connection, IEnumerable<Guid> ids, CancellationToken ct = default)
    {
        var result = new Dictionary<Guid, ItemInfo>();
        var arr = ids.Distinct().ToArray();
        if (arr.Length == 0) return result;
        await using var cmd = new Npgsql.NpgsqlCommand("select id, code, name, kind, uom_code, is_active from masterdata.items where id = any(@ids)", (Npgsql.NpgsqlConnection)connection);
        cmd.Parameters.AddWithValue("ids", arr);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) result[r.GetGuid(0)] = new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetBoolean(5));
        return result;
    }
}
