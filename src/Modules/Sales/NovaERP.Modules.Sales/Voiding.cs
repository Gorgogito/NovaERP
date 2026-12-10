using NovaERP.Modules.Treasury.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NovaERP.Modules.Accounting.Contracts;
using NovaERP.Modules.EInvoicing.Contracts;
using NovaERP.Modules.Inventory.Contracts;
using NovaERP.Modules.Platform.Contracts;
using NovaERP.Modules.Sales.Contracts;
using NovaERP.BuildingBlocks;

namespace NovaERP.Modules.Sales;

/// <summary>Pide la anulación (baja) de un comprobante o nota. La reversa contable y de stock ocurre cuando la baja es aceptada.</summary>
internal static partial class Endpoints
{
    private static void MapVoiding(RouteGroupBuilder g)
    {
        g.MapPost("/invoices/{id:guid}/void", (Guid id, VoidRequest r, HttpContext ctx, ITenantDatabase db, IElectronicInvoicing einv, IOpenItems openItems, IAuditWriter audit) =>
            db.RunAsync(ctx, c => RequestVoid(false, id, r, ctx, c, einv, openItems, audit))).RequireAuthorization(SalesPermissions.Void);
        g.MapPost("/notes/{id:guid}/void", (Guid id, VoidRequest r, HttpContext ctx, ITenantDatabase db, IElectronicInvoicing einv, IOpenItems openItems, IAuditWriter audit) =>
            db.RunAsync(ctx, c => RequestVoid(true, id, r, ctx, c, einv, openItems, audit))).RequireAuthorization(SalesPermissions.Void);
    }

    private static async Task<IResult> RequestVoid(bool isNote, Guid id, VoidRequest r, HttpContext ctx, NpgsqlConnection c, IElectronicInvoicing einv, IOpenItems openItems, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        var reason = r.Reason?.Trim() ?? "";
        if (reason.Length is < 3 or > 100) return Problem(400, "Indique el motivo de la anulación (3 a 100 caracteres).");

        await using var tx = await c.BeginTransactionAsync(ct);
        // Se bloquea el comprobante de origen: ni se emiten notas ni se pide otra baja mientras se registra esta.
        var lockSql = isNote
            ? "select i.number from sales.invoices i join sales.notes n on n.invoice_id = i.id where n.id = @id for update of i"
            : "select number from sales.invoices where id = @id for update";
        await using (var q = new NpgsqlCommand(lockSql, c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            if (await q.ExecuteScalarAsync(ct) is null) return Results.NotFound();
        }
        if (!isNote)
        {
            await using var q = new NpgsqlCommand("select exists(select 1 from sales.notes n where n.invoice_id = @id and not exists (select 1 from sales.voidings v where v.source_id = n.id))", c, tx);
            q.Parameters.AddWithValue("id", id);
            if ((bool)(await q.ExecuteScalarAsync(ct))!) return Problem(409, "El comprobante tiene notas vigentes: anúlelas primero.");
        }

        if (!isNote && await openItems.AppliedAsync(c, tx, id, ct) != 0) return Problem(409, "El comprobante tiene cobros aplicados: revierta primero los cobros.");
        var request = await einv.RequestVoidAsync(c, tx, id, reason, CurrentUser.Id(ctx), ct);
        if (!request.Ok) return Problem(409, request.Error!);
        await openItems.SetHoldAsync(c, tx, id, true, ct);                                  // sin cobros mientras la baja está en curso
        await audit.WriteAsync(c, tx, ctx, "sales.void_request", isNote ? "sales_note" : "sales_invoice", id.ToString(), new { reason }, ct);
        await tx.CommitAsync(ct);

        // Envío fuera de la transacción: si el OSE falla, la baja queda pendiente y se reintenta desde la bandeja de envíos.
        var batch = await einv.ProcessBatchAsync(c, request.BatchId!.Value, ct);
        return Results.Ok(batch);
    }
}

/// <summary>Cuando la baja es aceptada: revierte el asiento y el movimiento de inventario, en la misma transacción que marca la anulación.</summary>
internal sealed class SalesVoidingListener(IJournalPosting journal, IInventoryPosting inventory, IOpenItems openItems) : IVoidingListener
{
    public Task OnVoidRejectedAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, CancellationToken ct = default) => openItems.SetHoldAsync(c, tx, sourceId, false, ct);

    public async Task<string?> OnVoidedAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, string reason, Guid? userId, CancellationToken ct = default)
    {
        Guid? entry; Guid? movement; string number;
        await using (var q = new NpgsqlCommand("""
            select journal_entry_id, inventory_movement_id, number from sales.invoices where id = @id
            union all select journal_entry_id, inventory_movement_id, number from sales.notes where id = @id
            """, c, tx))
        {
            q.Parameters.AddWithValue("id", sourceId);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;                                  // no es un documento de ventas
            entry = r.IsDBNull(0) ? null : r.GetGuid(0); movement = r.IsDBNull(1) ? null : r.GetGuid(1); number = r.GetString(2);
        }
        if (entry is null) return $"El comprobante {number} no tiene asiento que revertir.";
        var date = PeruTime.Today;
        var text = $"Anulación de {number}: {reason}";

        PostedMovement? back = null;
        if (movement is { } m)
        {
            var inv = await inventory.ReverseAsync(c, tx, m, date, text, userId, ct);
            if (!inv.Ok) return $"Inventario: {inv.Error}";
            back = inv.Movement;
        }
        var je = await journal.ReverseAsync(c, tx, entry.Value, date, text, userId, ct);
        if (!je.Ok) return $"Contabilidad: {je.Error}";

        await using var ins = new NpgsqlCommand("insert into sales.voidings(source_id, reason, journal_entry_id, journal_number, inventory_movement_id, inventory_number, created_by) values (@s, @r, @je, @jn, @mv, @mn, @by)", c, tx);
        ins.Parameters.AddWithValue("s", sourceId); ins.Parameters.AddWithValue("r", reason); ins.Parameters.AddWithValue("je", je.Entry!.Id); ins.Parameters.AddWithValue("jn", je.Entry.Number);
        ins.Parameters.AddWithValue("mv", (object?)back?.Id ?? DBNull.Value); ins.Parameters.AddWithValue("mn", (object?)back?.Number ?? DBNull.Value);
        ins.Parameters.AddWithValue("by", (object?)userId ?? DBNull.Value);
        await ins.ExecuteNonQueryAsync(ct);
        await openItems.CancelAsync(c, tx, sourceId, ct);
        return null;
    }
}
