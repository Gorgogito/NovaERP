using NovaERP.Modules.Books;
using Npgsql;
using NovaERP.BuildingBlocks;
using NovaERP.Modules.Accounting;
using NovaERP.Modules.Approvals;
using NovaERP.Modules.Crm;
using NovaERP.Modules.Sales;
using NovaERP.Modules.Purchasing;
using NovaERP.Modules.Treasury;
using NovaERP.Modules.EInvoicing;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.OseEmulator;
using NovaERP.Modules.Inventory;
using NovaERP.Modules.MasterData;
using NovaERP.Modules.Platform;

var builder = WebApplication.CreateBuilder(args);

// Módulos registrados explícitamente (sin reflexión). Cada rebanada agrega el suyo aquí.
IModule[] modules = [new PlatformModule(), new AccountingModule(), new MasterDataModule(), new CrmModule(), new InventoryModule(), new ApprovalsModule(), new SalesModule(), new EInvoicingModule(), new TreasuryModule(), new PurchasingModule(), new BooksModule()];

builder.Services.AddOpenApi();
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [])
    .AllowAnyHeader().AllowAnyMethod()));
foreach (var m in modules) m.Register(builder.Services, builder.Configuration);

// OSE: por ahora solo el emulador (ADR 0006), y únicamente si se pide de forma explícita con Ose:Mode=emulator.
// Sin esa configuración los comprobantes se generan y quedan pendientes de envío.
if (string.Equals(builder.Configuration["Ose:Mode"], "emulator", StringComparison.OrdinalIgnoreCase))
{
    var maxAge = builder.Configuration.GetValue<int?>("Ose:EmulatorMaxAgeDays");
    builder.Services.AddSingleton<IOseGateway>(_ => new OseEmulatorGateway(maxAgeDays: maxAge));
}

var app = builder.Build();

foreach (var m in modules) await m.OnStartupAsync(app.Services);

if (app.Environment.IsDevelopment()) app.MapOpenApi();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

// Vivo: el proceso responde. Listo: sus dependencias (PostgreSQL) responden.
app.MapGet("/health/live", () => Results.Ok(new { status = "live" }));
app.MapGet("/health/ready", async (IConfiguration cfg, CancellationToken ct) =>
{
    var cs = cfg.GetConnectionString("Default");
    if (string.IsNullOrWhiteSpace(cs))
        return Results.Json(new { status = "degraded", database = "not-configured" }, statusCode: 503);
    try
    {
        await using var conn = new NpgsqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("select 1", conn);
        await cmd.ExecuteScalarAsync(ct);
        return Results.Ok(new { status = "ready", database = "ok" });
    }
    catch (Exception)
    {
        // No se expone el detalle (puede contener host/usuario).
        return Results.Json(new { status = "degraded", database = "unreachable" }, statusCode: 503);
    }
});

foreach (var m in modules) m.MapEndpoints(app);

app.Run();

public partial class Program;
