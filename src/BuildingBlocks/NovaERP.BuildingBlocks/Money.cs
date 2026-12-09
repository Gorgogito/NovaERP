namespace NovaERP.BuildingBlocks;

/// <summary>
/// Importe monetario inmutable: monto decimal + código de moneda ISO 4217 (p. ej. PEN, USD).
/// Nunca se usa double/float para dinero. Las operaciones entre monedas distintas lanzan excepción.
/// </summary>
public readonly record struct Money
{
    public const MidpointRounding DefaultRounding = MidpointRounding.AwayFromZero;

    public decimal Amount { get; }
    public string Currency { get; }

    public Money(decimal amount, string currency)
    {
        if (string.IsNullOrWhiteSpace(currency) || currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper))
            throw new ArgumentException("La moneda debe ser un código ISO 4217 de 3 letras mayúsculas.", nameof(currency));
        Amount = amount;
        Currency = currency;
    }

    public static Money Zero(string currency) => new(0m, currency);

    public Money Add(Money other) { EnsureSame(other); return new(Amount + other.Amount, Currency); }
    public Money Subtract(Money other) { EnsureSame(other); return new(Amount - other.Amount, Currency); }
    public Money Multiply(decimal factor) => new(Amount * factor, Currency);
    public Money Negate() => new(-Amount, Currency);

    public static Money operator +(Money a, Money b) => a.Add(b);
    public static Money operator -(Money a, Money b) => a.Subtract(b);

    /// <summary>Redondea a <paramref name="decimals"/> decimales (por defecto 2, mitad alejándose de cero).</summary>
    public Money Round(int decimals = 2, MidpointRounding mode = DefaultRounding)
        => new(Math.Round(Amount, decimals, mode), Currency);

    /// <summary>
    /// Reparte el importe en partes proporcionales a <paramref name="ratios"/> sin perder ni crear centavos:
    /// la suma de las partes es exactamente igual al importe (redondeado a <paramref name="decimals"/>).
    /// El resto se asigna de a una unidad mínima a las primeras partes.
    /// </summary>
    public IReadOnlyList<Money> Allocate(IReadOnlyList<decimal> ratios, int decimals = 2)
    {
        if (ratios.Count == 0) throw new ArgumentException("Se requiere al menos una proporción.", nameof(ratios));
        if (ratios.Any(r => r < 0)) throw new ArgumentException("Las proporciones no pueden ser negativas.", nameof(ratios));
        var total = ratios.Sum();
        if (total <= 0) throw new ArgumentException("La suma de proporciones debe ser positiva.", nameof(ratios));

        var unit = 1m / (decimal)Math.Pow(10, decimals);
        var sign = Amount < 0 ? -1m : 1m;
        var abs = Math.Round(Math.Abs(Amount), decimals, DefaultRounding);

        var parts = ratios.Select(r => Math.Floor(abs * r / total / unit) * unit).ToArray();
        var remainder = abs - parts.Sum();
        for (var i = 0; remainder > 0 && i < parts.Length; i++)
        {
            if (ratios[i] == 0) continue;
            parts[i] += unit;
            remainder -= unit;
        }
        var currency = Currency;
        return parts.Select(p => new Money(sign * p, currency)).ToList();
    }

    public override string ToString() => $"{Amount:0.00####} {Currency}";

    private void EnsureSame(Money other)
    {
        if (Currency != other.Currency)
            throw new InvalidOperationException($"No se pueden combinar monedas distintas ({Currency} y {other.Currency}).");
    }
}
