using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using NovaERP.Modules.MasterData.Contracts;

namespace NovaERP.Modules.MasterData;

internal static class Store
{
    internal static NpgsqlParameter Json(string name, IReadOnlyDictionary<string, object?> values)
        => new(name, NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(values) };

    private static JsonElement ParseJson(string s) { using var d = JsonDocument.Parse(s); return d.RootElement.Clone(); }
    private static string? S(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    // ---------- unidades ----------
    public static async Task<IReadOnlyList<UomDto>> UomsAsync(NpgsqlConnection c, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("select code, name, is_active from masterdata.uoms order by code", c);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var l = new List<UomDto>();
        while (await r.ReadAsync(ct)) l.Add(new(r.GetString(0), r.GetString(1), r.GetBoolean(2)));
        return l;
    }

    // ---------- socios ----------
    private const string PCols = "id, code, is_customer, is_supplier, doc_type, doc_number, legal_name, trade_name, email, phone, address, payment_terms_days, credit_limit, currency_code, is_active, udf::text";

    public static async Task<PartnerDto?> GetPartnerAsync(NpgsqlConnection c, Guid id, NpgsqlTransaction? tx, CancellationToken ct)
    {
        PartnerDto? p = null;
        await using (var cmd = new NpgsqlCommand($"select {PCols} from masterdata.partners where id = @id", c, tx))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            p = new(r.GetGuid(0), r.GetString(1), r.GetBoolean(2), r.GetBoolean(3), r.GetString(4), S(r, 5), r.GetString(6), S(r, 7), S(r, 8), S(r, 9), S(r, 10),
                r.GetInt32(11), r.GetDecimal(12), r.GetString(13), r.GetBoolean(14), ParseJson(r.GetString(15)), []);
        }
        var contacts = new List<ContactDto>();
        await using (var cmd = new NpgsqlCommand("select id, name, role, email, phone from masterdata.partner_contacts where partner_id = @id order by name", c, tx))
        {
            cmd.Parameters.AddWithValue("id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) contacts.Add(new(r.GetGuid(0), r.GetString(1), S(r, 2), S(r, 3), S(r, 4)));
        }
        return p with { Contacts = contacts };
    }

    public static async Task<IReadOnlyList<PartnerSummary>> ListPartnersAsync(NpgsqlConnection c, string? q, string? role, string? after, int take, bool? active, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            select id, code, doc_type, doc_number, legal_name, is_customer, is_supplier, is_active from masterdata.partners
            where (@q::text is null or lower(legal_name) like '%' || lower(@q::text) || '%' or lower(coalesce(trade_name, '')) like '%' || lower(@q::text) || '%'
                   or doc_number like @q::text || '%' or code like upper(@q::text) || '%')
              and (@role::text is null or (@role::text = 'customer' and is_customer) or (@role::text = 'supplier' and is_supplier))
              and (@active::boolean is null or is_active = @active::boolean)
              and (@after::text is null or code > @after::text)
            order by code limit @take
            """, c);
        cmd.Parameters.AddWithValue("q", (object?)Like(q) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("role", (object?)role ?? DBNull.Value);
        cmd.Parameters.AddWithValue("active", (object?)active ?? DBNull.Value);
        cmd.Parameters.AddWithValue("after", (object?)after ?? DBNull.Value);
        cmd.Parameters.AddWithValue("take", Math.Clamp(take, 1, 200));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var l = new List<PartnerSummary>();
        while (await r.ReadAsync(ct)) l.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), S(r, 3), r.GetString(4), r.GetBoolean(5), r.GetBoolean(6), r.GetBoolean(7)));
        return l;
    }

    internal static string? Like(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static void PartnerParams(NpgsqlCommand cmd, SavePartnerRequest r, IReadOnlyDictionary<string, object?> udf)
    {
        cmd.Parameters.AddWithValue("cu", r.IsCustomer); cmd.Parameters.AddWithValue("su", r.IsSupplier);
        cmd.Parameters.AddWithValue("dt", r.DocType); cmd.Parameters.AddWithValue("dn", (object?)r.DocNumber?.Trim() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("ln", r.LegalName.Trim()); cmd.Parameters.AddWithValue("tn", (object?)r.TradeName?.Trim() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("em", (object?)r.Email?.Trim() ?? DBNull.Value); cmd.Parameters.AddWithValue("ph", (object?)r.Phone?.Trim() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("ad", (object?)r.Address?.Trim() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("pt", r.PaymentTermsDays); cmd.Parameters.AddWithValue("cl", r.CreditLimit);
        cmd.Parameters.AddWithValue("cc", r.CurrencyCode ?? "PEN"); cmd.Parameters.AddWithValue("ac", r.IsActive);
        cmd.Parameters.Add(Json("udf", udf));
    }

    public static async Task InsertPartnerAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, string code, SavePartnerRequest r, IReadOnlyDictionary<string, object?> udf, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            insert into masterdata.partners(id, code, is_customer, is_supplier, doc_type, doc_number, legal_name, trade_name, email, phone, address, payment_terms_days, credit_limit, currency_code, is_active, udf)
            values (@id, @code, @cu, @su, @dt, @dn, @ln, @tn, @em, @ph, @ad, @pt, @cl, @cc, @ac, @udf)
            """, c, tx);
        cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("code", code); PartnerParams(cmd, r, udf);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static async Task<bool> UpdatePartnerAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, SavePartnerRequest r, IReadOnlyDictionary<string, object?> udf, IReadOnlyList<string> activeKeys, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            update masterdata.partners set is_customer=@cu, is_supplier=@su, doc_type=@dt, doc_number=@dn, legal_name=@ln, trade_name=@tn, email=@em, phone=@ph,
                address=@ad, payment_terms_days=@pt, credit_limit=@cl, currency_code=@cc, is_active=@ac, udf=(udf - @keys) || @udf where id=@id
            """, c, tx);
        cmd.Parameters.AddWithValue("id", id); PartnerParams(cmd, r, udf); cmd.Parameters.AddWithValue("keys", activeKeys.ToArray());
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public static async Task<Guid?> AddContactAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid partnerId, SaveContactRequest r, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("insert into masterdata.partner_contacts(id, partner_id, name, role, email, phone) select @id, @p, @n, @r, @e, @t where exists (select 1 from masterdata.partners where id = @p)", c, tx);
        var id = Guid.NewGuid();
        cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("p", partnerId); cmd.Parameters.AddWithValue("n", r.Name.Trim());
        cmd.Parameters.AddWithValue("r", (object?)r.Role?.Trim() ?? DBNull.Value); cmd.Parameters.AddWithValue("e", (object?)r.Email?.Trim() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("t", (object?)r.Phone?.Trim() ?? DBNull.Value);
        return await cmd.ExecuteNonQueryAsync(ct) == 1 ? id : null;
    }

    public static async Task<bool> DeleteContactAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid partnerId, Guid contactId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("delete from masterdata.partner_contacts where id = @c and partner_id = @p", c, tx);
        cmd.Parameters.AddWithValue("c", contactId); cmd.Parameters.AddWithValue("p", partnerId);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    // ---------- artículos ----------
    private const string ICols = "id, code, name, kind, uom_code, is_sold, is_purchased, tax_affectation, list_price, currency_code, is_active, udf::text, existence_type";
    private static ItemDto ReadItem(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetBoolean(5), r.GetBoolean(6),
        r.GetString(7), r.GetDecimal(8), r.GetString(9), r.GetBoolean(10), ParseJson(r.GetString(11)), r.GetString(12));

    public static async Task<ItemDto?> GetItemAsync(NpgsqlConnection c, Guid id, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"select {ICols} from masterdata.items where id = @id", c);
        cmd.Parameters.AddWithValue("id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadItem(r) : null;
    }

    public static async Task<IReadOnlyList<ItemDto>> ListItemsAsync(NpgsqlConnection c, string? q, string? kind, string? after, int take, bool? active, string? use, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"""
            select {ICols} from masterdata.items
            where (@q::text is null or lower(name) like '%' || lower(@q::text) || '%' or code like upper(@q::text) || '%')
              and (@k::text is null or kind = @k::text) and (@after::text is null or code > @after::text)
              and (@active::boolean is null or is_active = @active::boolean)
              and (@use::text is null or (@use::text = 'sale' and is_sold) or (@use::text = 'purchase' and is_purchased))
            order by code limit @take
            """, c);
        cmd.Parameters.AddWithValue("q", (object?)Like(q) ?? DBNull.Value); cmd.Parameters.AddWithValue("k", (object?)kind ?? DBNull.Value);
        cmd.Parameters.AddWithValue("after", (object?)after ?? DBNull.Value); cmd.Parameters.AddWithValue("take", Math.Clamp(take, 1, 200));
        cmd.Parameters.AddWithValue("active", (object?)active ?? DBNull.Value); cmd.Parameters.AddWithValue("use", (object?)use ?? DBNull.Value);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var l = new List<ItemDto>();
        while (await r.ReadAsync(ct)) l.Add(ReadItem(r));
        return l;
    }

    private static void ItemParams(NpgsqlCommand cmd, SaveItemRequest r, IReadOnlyDictionary<string, object?> udf)
    {
        cmd.Parameters.AddWithValue("n", r.Name.Trim()); cmd.Parameters.AddWithValue("k", r.Kind); cmd.Parameters.AddWithValue("u", r.UomCode);
        cmd.Parameters.AddWithValue("s", r.IsSold); cmd.Parameters.AddWithValue("p", r.IsPurchased); cmd.Parameters.AddWithValue("t", r.TaxAffectation);
        cmd.Parameters.AddWithValue("lp", r.ListPrice); cmd.Parameters.AddWithValue("cc", r.CurrencyCode ?? "PEN"); cmd.Parameters.AddWithValue("a", r.IsActive);
        cmd.Parameters.Add(Json("udf", udf));
        cmd.Parameters.Add(new NpgsqlParameter("et", NpgsqlTypes.NpgsqlDbType.Text) { Value = (object?)r.ExistenceType ?? DBNull.Value });
    }

    public static async Task InsertItemAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, SaveItemRequest r, IReadOnlyDictionary<string, object?> udf, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("insert into masterdata.items(id, code, name, kind, uom_code, is_sold, is_purchased, tax_affectation, list_price, currency_code, is_active, udf, existence_type) values (@id, @code, @n, @k, @u, @s, @p, @t, @lp, @cc, @a, @udf, coalesce(@et, '01'))", c, tx);
        cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("code", r.Code); ItemParams(cmd, r, udf);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>El código del artículo no cambia (otros documentos lo referencian).</summary>
    public static async Task<bool> UpdateItemAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, SaveItemRequest r, IReadOnlyDictionary<string, object?> udf, IReadOnlyList<string> activeKeys, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("update masterdata.items set name=@n, kind=@k, uom_code=@u, is_sold=@s, is_purchased=@p, tax_affectation=@t, list_price=@lp, currency_code=@cc, is_active=@a, udf=(udf - @keys) || @udf, existence_type=coalesce(@et, existence_type) where id=@id", c, tx);
        cmd.Parameters.AddWithValue("id", id); ItemParams(cmd, r, udf); cmd.Parameters.AddWithValue("keys", activeKeys.ToArray());
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }
}
