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

        // Comprobante rechazado por SUNAT/OSE: no tiene validez, así que se deshacen sus efectos.
        g.MapPost("/invoices/{id:guid}/revert-rejected", (Guid id, HttpContext ctx, ITenantDatabase db, IElectronicInvoicing einv, IJournalPosting journal, IInventoryPosting inventory, IOpenItems openItems, IAuditWriter audit) =>
            db.RunAsync(ctx, c => RevertRejected(false, id, ctx, c, einv, new(journal, inventory, openItems), openItems, audit))).RequireAuthorization(SalesPermissions.Void);
        g.MapPost("/notes/{id:guid}/revert-rejected", (Guid id, HttpContext ctx, ITenantDatabase db, IElectronicInvoicing einv, IJournalPosting journal, IInventoryPosting inventory, IOpenItems openItems, IAuditWriter audit) =>
            db.RunAsync(ctx, c => RevertRejected(true, id, ctx, c, einv, new(journal, inventory, openItems), openItems, audit))).RequireAuthorization(SalesPermissions.Void);
    }

    private static async Task<IResult> RevertRejected(bool isNote, Guid id, HttpContext ctx, NpgsqlConnection c, IElectronicInvoicing einv, SalesReversal reversal, IOpenItems openItems, IAuditWriter audit)
    {
        var ct = ctx.RequestAborted;
        await using var tx = await c.BeginTransactionAsync(ct);
        // Se bloquea el comprobante de origen para que dos peticiones no reviertan lo mismo.
        var lockSql = isNote
            ? "select i.order_id from sales.invoices i join sales.notes n on n.invoice_id = i.id where n.id = @id for update of i"
            : "select order_id from sales.invoices where id = @id for update";
        Guid orderId;
        await using (var q = new NpgsqlCommand(lockSql, c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            if (await q.ExecuteScalarAsync(ct) is not Guid found) return Results.NotFound();
            orderId = found;
        }
        var electronic = await einv.GetAsync(c, id, ct);
        if (electronic?.Status != EDocStatuses.Rejected) return Problem(409, "Solo se revierte un comprobante rechazado por SUNAT/OSE.");
        await using (var q = new NpgsqlCommand("select exists(select 1 from sales.voidings where source_id = @id)", c, tx))
        {
            q.Parameters.AddWithValue("id", id);
            if ((bool)(await q.ExecuteScalarAsync(ct))!) return Problem(409, "El comprobante ya fue revertido.");
        }
        if (!isNote && await openItems.AppliedAsync(c, tx, id, ct) != 0) return Problem(409, "El comprobante tiene cobros aplicados: revierta primero los cobros.");

        var issueDate = await SalesReversal.IssueDateAsync(c, tx, id, ct);
        var reason = $"Rechazado {electronic.ResponseCode}: {electronic.ResponseDescription}";
        if (await reversal.ApplyAsync(c, tx, id, "Reversión por rechazo de", reason, CurrentUser.Id(ctx), issueDate, ct) is { } problem) return Problem(409, problem);
        // El pedido vuelve a quedar confirmado: puede facturarse de nuevo (con otro número) o cancelarse.
        if (!isNote)
        {
            await using var q = new NpgsqlCommand("select is_advance from sales.invoices where id = @id", c, tx);
            q.Parameters.AddWithValue("id", id);
            if (!(bool)(await q.ExecuteScalarAsync(ct))!) await Store.SetStatusAsync(c, tx, orderId, OrderStatuses.Confirmed, null, false, ct);
        }
        await audit.WriteAsync(c, tx, ctx, "sales.revert_rejected", isNote ? "sales_note" : "sales_invoice", id.ToString(), new { electronic.Number, reason }, ct);
        await tx.CommitAsync(ct);
        return isNote ? Results.Ok(await NoteWithElectronic(c, einv, id, ct)) : Results.Ok(await WithElectronic(c, einv, id, ct));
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
        if (!isNote && await Advances.AppliedAsync(c, tx, id, ct)) return Problem(409, "El anticipo ya está descontado en una factura: anule primero esa factura.");
        if (isNote)
        {
            // Quitar la nota que devolvió un anticipo lo revive: solo si el pedido todavía no se facturó ni se canceló.
            await using var q = new NpgsqlCommand("""
                select exists(select 1 from sales.notes n join sales.invoices i on i.id = n.invoice_id join sales.orders o on o.id = i.order_id
                              where n.id = @id and n.doc_type_code = '07' and i.is_advance and o.status <> 'confirmed')
                """, c, tx);
            q.Parameters.AddWithValue("id", id);
            if ((bool)(await q.ExecuteScalarAsync(ct))!) return Problem(409, "La nota devuelve un anticipo de un pedido ya facturado o cancelado: no se anula.");
        }
        if (isNote && await SalesReversal.LeavesNegativeBalanceAsync(c, tx, openItems, id, ct)) return Problem(409, SalesReversal.CollectedMessage);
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

    // Un comprobante rechazado no se cobra hasta que se regularice.
    public Task OnRejectedAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, CancellationToken ct = default) => openItems.SetHoldAsync(c, tx, sourceId, true, ct);

    public async Task<string?> OnVoidedAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, string reason, Guid? userId, CancellationToken ct = default) =>
        await new SalesReversal(journal, inventory, openItems).ApplyAsync(c, tx, sourceId, "Anulación de", reason, userId, await SalesReversal.IssueDateAsync(c, tx, sourceId, ct), ct);
}

/// <summary>Deshace los efectos de un comprobante o nota (asiento, stock y saldo) y lo deja registrado en sales.voidings.</summary>
internal sealed class SalesReversal(IJournalPosting journal, IInventoryPosting inventory, IOpenItems openItems)
{
    public const string CollectedMessage = "Los cobros aplicados superan el saldo que quedaría sin la nota de débito: revierta primero los cobros.";

    public static async Task<DateOnly?> IssueDateAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand("select coalesce(operation_date, issue_date) from sales.invoices where id = @id union all select coalesce(operation_date, issue_date) from sales.notes where id = @id", c, tx);
        q.Parameters.AddWithValue("id", sourceId);
        await using var r = await q.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? r.GetFieldValue<DateOnly>(0) : null;
    }

    /// <summary>Quitar una nota de débito reduce el saldo del comprobante: no puede quedar negativo.</summary>
    public static async Task<bool> LeavesNegativeBalanceAsync(NpgsqlConnection c, NpgsqlTransaction tx, IOpenItems openItems, Guid sourceId, CancellationToken ct)
    {
        Guid invoiceId; decimal total;
        await using (var q = new NpgsqlCommand("select invoice_id, total from sales.notes where id = @id and doc_type_code = '08'", c, tx))
        {
            q.Parameters.AddWithValue("id", sourceId);
            await using var r = await q.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return false;
            invoiceId = r.GetGuid(0); total = r.GetDecimal(1);
        }
        return await openItems.BalanceAsync(c, tx, invoiceId, ct) is { } balance && balance < total;
    }

    /// <param name="action">Encabezado de la glosa; sigue el número del comprobante.</param>
    /// <param name="journalDate">Fecha preferida del contra-asiento; si su periodo está cerrado se usa la de hoy. El stock siempre se revierte hoy.</param>
    public async Task<string?> ApplyAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid sourceId, string action, string reason, Guid? userId, DateOnly? journalDate, CancellationToken ct)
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
        if (await LeavesNegativeBalanceAsync(c, tx, openItems, sourceId, ct)) return CollectedMessage;
        var text = $"{action} {number}: {reason}";

        PostedMovement? back = null;
        if (movement is { } m)
        {
            var inv = await inventory.ReverseAsync(c, tx, m, date, text, userId, ct);
            if (!inv.Ok) return $"Inventario: {inv.Error}";
            back = inv.Movement;
        }
        var je = await journal.ReverseAsync(c, tx, entry.Value, journalDate ?? date, text, userId, ct);
        if (!je.Ok && journalDate is { } preferred && preferred != date) je = await journal.ReverseAsync(c, tx, entry.Value, date, text, userId, ct);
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
