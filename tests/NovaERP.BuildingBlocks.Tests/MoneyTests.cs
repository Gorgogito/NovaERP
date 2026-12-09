using NovaERP.BuildingBlocks;

namespace NovaERP.BuildingBlocks.Tests;

public class MoneyTests
{
    [Fact]
    public void Suma_misma_moneda()
        => Assert.Equal(new Money(15.50m, "PEN"), new Money(10m, "PEN") + new Money(5.50m, "PEN"));

    [Fact]
    public void Sumar_monedas_distintas_lanza()
        => Assert.Throws<InvalidOperationException>(() => new Money(1m, "PEN") + new Money(1m, "USD"));

    [Theory]
    [InlineData("")]
    [InlineData("pe")]
    [InlineData("pen")]
    [InlineData("PENN")]
    public void Moneda_invalida_lanza(string moneda)
        => Assert.Throws<ArgumentException>(() => new Money(1m, moneda));

    [Theory]
    [InlineData(1.005, 1.01)]   // mitad se aleja de cero (no "banker's rounding")
    [InlineData(2.675, 2.68)]
    [InlineData(-1.005, -1.01)]
    [InlineData(1.004, 1.00)]
    public void Redondeo_comercial(decimal entrada, decimal esperado)
        => Assert.Equal(esperado, new Money(entrada, "PEN").Round().Amount);

    [Fact]
    public void Allocate_no_pierde_centavos()
    {
        var partes = new Money(100m, "PEN").Allocate([1m, 1m, 1m]);
        Assert.Equal(3, partes.Count);
        Assert.Equal(100m, partes.Sum(p => p.Amount));
        Assert.Equal([33.34m, 33.33m, 33.33m], partes.Select(p => p.Amount));
    }

    [Fact]
    public void Allocate_respeta_proporciones_y_negativos()
    {
        var partes = new Money(-10m, "USD").Allocate([70m, 30m]);
        Assert.Equal([-7m, -3m], partes.Select(p => p.Amount));
    }

    [Fact]
    public void Allocate_proporcion_cero_no_recibe_resto()
    {
        var partes = new Money(0.01m, "PEN").Allocate([0m, 1m]);
        Assert.Equal([0m, 0.01m], partes.Select(p => p.Amount));
    }

    [Fact]
    public void Allocate_valida_argumentos()
    {
        var m = new Money(1m, "PEN");
        Assert.Throws<ArgumentException>(() => m.Allocate([]));
        Assert.Throws<ArgumentException>(() => m.Allocate([-1m, 2m]));
        Assert.Throws<ArgumentException>(() => m.Allocate([0m, 0m]));
    }
}
