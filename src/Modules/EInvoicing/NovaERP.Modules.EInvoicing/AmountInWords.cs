namespace NovaERP.Modules.EInvoicing;

/// <summary>Monto en letras para la leyenda 1000 del comprobante: «SON: CIENTO DIECIOCHO CON 00/100 SOLES».</summary>
public static class AmountInWords
{
    private static readonly string[] Units = ["", "UNO", "DOS", "TRES", "CUATRO", "CINCO", "SEIS", "SIETE", "OCHO", "NUEVE", "DIEZ", "ONCE", "DOCE", "TRECE", "CATORCE", "QUINCE",
        "DIECISEIS", "DIECISIETE", "DIECIOCHO", "DIECINUEVE", "VEINTE", "VEINTIUNO", "VEINTIDOS", "VEINTITRES", "VEINTICUATRO", "VEINTICINCO", "VEINTISEIS", "VEINTISIETE", "VEINTIOCHO", "VEINTINUEVE"];
    private static readonly string[] Tens = ["", "", "", "TREINTA", "CUARENTA", "CINCUENTA", "SESENTA", "SETENTA", "OCHENTA", "NOVENTA"];
    private static readonly string[] Hundreds = ["", "CIENTO", "DOSCIENTOS", "TRESCIENTOS", "CUATROCIENTOS", "QUINIENTOS", "SEISCIENTOS", "SETECIENTOS", "OCHOCIENTOS", "NOVECIENTOS"];

    private static string Below1000(int n, bool apocope)
    {
        if (n == 0) return "";
        if (n == 100) return "CIEN";
        var h = n / 100; var r = n % 100; var parts = new List<string>();
        if (h > 0) parts.Add(Hundreds[h]);
        if (r > 0)
        {
            if (r < 30) parts.Add(apocope && (r % 10 == 1) && r != 11 ? Units[r][..^1] : Units[r]);
            else
            {
                var t = Tens[r / 10]; var u = r % 10;
                parts.Add(u == 0 ? t : $"{t} Y {(apocope && u == 1 ? "UN" : Units[u])}");
            }
        }
        return string.Join(" ", parts);
    }

    /// <summary>Hasta 999 999 (con apócope «UN» cuando antecede a MIL o MILLONES).</summary>
    private static string Under1M(int n, bool apocopeUnits)
    {
        var thousands = n / 1000; var units = n % 1000; var parts = new List<string>();
        if (thousands > 0) parts.Add(thousands == 1 ? "MIL" : $"{Below1000(thousands, true)} MIL");
        if (units > 0) parts.Add(Below1000(units, apocopeUnits));
        return string.Join(" ", parts);
    }

    public static string Integer(long n)
    {
        if (n < 0 || n > 999_999_999_999) throw new ArgumentOutOfRangeException(nameof(n));
        if (n == 0) return "CERO";
        var millions = n / 1_000_000; var rest = (int)(n % 1_000_000); var parts = new List<string>();
        if (millions > 0) parts.Add(millions == 1 ? "UN MILLON" : $"{Under1M((int)(millions % 1_000_000), true)} MILLONES".Trim());
        if (rest > 0) parts.Add(Under1M(rest, false));
        return string.Join(" ", parts);
    }

    /// <summary>Texto del importe con céntimos en formato 00/100 y la moneda (PEN → SOLES, USD → DOLARES AMERICANOS).</summary>
    public static string Of(decimal amount, string currency)
    {
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
        var cents = (long)decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero);
        var name = currency switch { "PEN" => "SOLES", "USD" => "DOLARES AMERICANOS", "EUR" => "EUROS", _ => currency };
        return $"SON: {Integer(cents / 100)} CON {cents % 100:00}/100 {name}";
    }
}
