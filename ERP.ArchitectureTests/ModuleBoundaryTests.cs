using System.Reflection;
using NetArchTest.Rules;

namespace ERP.ArchitectureTests;

/// <summary>
/// Stage 31 Крок 5 rules 1–2: no module references another module — neither
/// as a project reference (assembly level, the literal rule) nor through type
/// usage (namespace level) — and module Services never touch a foreign
/// DbContext. Since Крок 4 cross-module reads travel through ERP.Contracts
/// read contracts; the kernel's ERP.Core.Data (CoreDbContext) is host data
/// that module services must not reach either.
/// </summary>
public class ModuleBoundaryTests
{
    [Theory]
    [MemberData(nameof(TestModules.ModulePairs), MemberType = typeof(TestModules))]
    public void Module_Assembly_Has_No_Sibling_Module_Reference(string module, string sibling)
    {
        // The literal plan rule: sibling ProjectReferences are gone since
        // Stage 31 Крок 4. Asserted at assembly-reference level so even a
        // dead reference (no type usage) fails the rule.
        var references = TestModules.AssemblyOf(module)
            .GetReferencedAssemblies()
            .Select(a => a.Name)
            .ToArray();

        Assert.DoesNotContain($"ERP.Modules.{sibling}", references);
    }

    [Theory]
    [MemberData(nameof(TestModules.ModulePairs), MemberType = typeof(TestModules))]
    public void Module_Types_DoNot_Use_Sibling_Module_Namespaces(string module, string sibling)
    {
        // The usage-level complement: not a single type in the module may
        // depend on the sibling's namespace tree (read contracts live in
        // ERP.Contracts, never inside a module).
        var result = Types.InAssembly(TestModules.AssemblyOf(module))
            .Should()
            .NotHaveDependencyOn($"ERP.Modules.{sibling}")
            .GetResult();

        Assert.True(result.IsSuccessful, Failures(result, $"{module} → ERP.Modules.{sibling}"));
    }

    [Theory]
    [MemberData(nameof(TestModules.ModuleNames), MemberType = typeof(TestModules))]
    public void Module_Services_DoNot_Use_Foreign_DbContexts(string module)
    {
        // Rule 2: ERP.Modules.<X>.Services may use their own DbContext but
        // never a sibling's .Data tree nor the kernel's ERP.Core.Data.
        var forbidden = TestModules.All
            .Where(m => m.Name != module)
            .Select(m => $"ERP.Modules.{m.Name}.Data")
            .Append("ERP.Core.Data")
            .ToArray();

        var result = Types.InAssembly(TestModules.AssemblyOf(module))
            .That()
            .ResideInNamespace($"ERP.Modules.{module}.Services")
            .Should()
            .NotHaveDependencyOnAny(forbidden)
            .GetResult();

        Assert.True(result.IsSuccessful, Failures(result, $"{module}.Services"));
    }

    private static string Failures(TestResult result, string scope) =>
        $"Architecture rule violation ({scope}): " +
        string.Join(", ", result.FailingTypeNames ?? []);
}
