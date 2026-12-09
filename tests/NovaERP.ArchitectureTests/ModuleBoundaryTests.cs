using System.Reflection;
using NetArchTest.Rules;

namespace NovaERP.ArchitectureTests;

/// <summary>
/// Reglas del monolito modular (ver docs/adr/0002). Si una de estas pruebas falla,
/// alguien rompió una frontera entre módulos.
/// </summary>
public class ModuleBoundaryTests
{
    private const string BuildingBlocks = "NovaERP.BuildingBlocks";
    private const string ModulePrefix = "NovaERP.Modules.";
    private const string HostName = "NovaERP.Api";

    private static IEnumerable<Assembly> LoadSolutionAssemblies()
    {
        var host = typeof(Program).Assembly;
        var seen = new Dictionary<string, Assembly>();
        void Visit(Assembly a)
        {
            if (a.GetName().Name is not { } n || !n.StartsWith("NovaERP.") || !seen.TryAdd(n, a)) return;
            foreach (var r in a.GetReferencedAssemblies().Where(r => r.Name!.StartsWith("NovaERP.")))
                Visit(Assembly.Load(r));
        }
        Visit(host);
        return seen.Values;
    }

    private static bool IsContracts(string name) => name.EndsWith(".Contracts");
    private static bool IsModule(string name) => name.StartsWith(ModulePrefix);
    private static string ModuleOf(string name) => name[ModulePrefix.Length..].Split('.')[0];

    [Fact]
    public void BuildingBlocks_no_depende_de_modulos_ni_del_host()
    {
        var asm = LoadSolutionAssemblies().Single(a => a.GetName().Name == BuildingBlocks);
        var result = Types.InAssembly(asm).ShouldNot().HaveDependencyOnAny(ModulePrefix.TrimEnd('.'), HostName).GetResult();
        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Contracts_solo_dependen_de_BuildingBlocks()
    {
        foreach (var asm in LoadSolutionAssemblies().Where(a => IsContracts(a.GetName().Name!)))
        {
            var bad = asm.GetReferencedAssemblies()
                .Select(r => r.Name!).Where(n => n.StartsWith("NovaERP.") && n != BuildingBlocks).ToList();
            Assert.True(bad.Count == 0, $"{asm.GetName().Name} referencia: {string.Join(", ", bad)}");
        }
    }

    [Fact]
    public void Un_modulo_solo_ve_los_Contracts_de_otros_modulos()
    {
        foreach (var asm in LoadSolutionAssemblies().Where(a => IsModule(a.GetName().Name!) && !IsContracts(a.GetName().Name!)))
        {
            var own = ModuleOf(asm.GetName().Name!);
            var bad = asm.GetReferencedAssemblies().Select(r => r.Name!)
                .Where(n => IsModule(n) && ModuleOf(n) != own && !IsContracts(n)).ToList();
            Assert.True(bad.Count == 0, $"{asm.GetName().Name} referencia internos de otro módulo: {string.Join(", ", bad)}");
        }
    }

    [Fact]
    public void Los_modulos_no_dependen_del_host()
    {
        foreach (var asm in LoadSolutionAssemblies().Where(a => IsModule(a.GetName().Name!)))
        {
            var refs = asm.GetReferencedAssemblies().Select(r => r.Name);
            Assert.DoesNotContain(HostName, refs);
        }
    }
}
