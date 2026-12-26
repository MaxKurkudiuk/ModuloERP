using System.Reflection;

namespace ERP.ArchitectureTests;

/// <summary>
/// The seven ERP.Modules.* assemblies under analysis, anchored through their
/// AssemblyMarker types — the same anchors ConfigureMediatR scans. Stage 31
/// Крок 5.
/// </summary>
internal static class TestModules
{
    public static readonly (string Name, Assembly Assembly)[] All =
    [
        ("Analytics", typeof(ERP.Modules.Analytics.AssemblyMarker).Assembly),
        ("CRM", typeof(ERP.Modules.CRM.AssemblyMarker).Assembly),
        ("Delivery", typeof(ERP.Modules.Delivery.AssemblyMarker).Assembly),
        ("Finance", typeof(ERP.Modules.Finance.AssemblyMarker).Assembly),
        ("Inventory", typeof(ERP.Modules.Inventory.AssemblyMarker).Assembly),
        ("Purchasing", typeof(ERP.Modules.Purchasing.AssemblyMarker).Assembly),
        ("Sales", typeof(ERP.Modules.Sales.AssemblyMarker).Assembly),
    ];

    public static Assembly AssemblyOf(string name) => All.First(m => m.Name == name).Assembly;

    /// <summary>Every ordered pair of distinct modules (self, sibling).</summary>
    public static IEnumerable<object[]> ModulePairs =>
        All.SelectMany(a => All.Where(b => !ReferenceEquals(b.Assembly, a.Assembly))
                .Select(b => new object[] { a.Name, b.Name }))
            .ToArray();

    /// <summary>Each module name on its own.</summary>
    public static IEnumerable<object[]> ModuleNames =>
        All.Select(m => new object[] { m.Name }).ToArray();
}
