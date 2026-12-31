using System.Reflection;

namespace ERP.ArchitectureTests;

/// <summary>
/// Stage 32 Крок 2: the extracted Inventory service is a thin web host over
/// the Inventory module. It may reference the module library, the integration
/// contracts and the bus composition root (transitively ERP.Core as the shared
/// kernel), but never the API host, another module, or the Core data layer.
/// </summary>
public class InventoryServiceBoundaryTests
{
    private static readonly Assembly ServiceAssembly =
        typeof(ERP.Services.Inventory.Middleware.CorrelationIdMiddleware).Assembly;

    private static readonly string[] AllowedModulePrefixes =
    [
        "ERP.Modules.Inventory",
    ];

    [Fact]
    public void InventoryService_References_No_Sibling_Modules_Or_Api_Host()
    {
        var referenced = ServiceAssembly.GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty)
            .ToArray();

        var offenders = referenced
            .Where(name =>
                name.StartsWith("ERP.Modules.", StringComparison.Ordinal)
                && !AllowedModulePrefixes.Any(prefix =>
                    name.StartsWith(prefix, StringComparison.Ordinal)))
            .Concat(referenced.Where(name => name.StartsWith("ERP.API", StringComparison.Ordinal)))
            .ToArray();

        Assert.True(
            offenders.Length == 0,
            "ERP.Services.Inventory must not reference sibling modules or the API host; found: "
                + string.Join(", ", offenders));
    }

    [Fact]
    public void InventoryService_Csproj_Has_No_Sibling_Module_ProjectReferences()
    {
        var csprojPath = Path.Combine(FindRepoRoot(), "ERP.Services.Inventory", "ERP.Services.Inventory.csproj");
        Assert.True(File.Exists(csprojPath), $"Inventory service csproj not found at {csprojPath}");

        var csproj = File.ReadAllText(csprojPath);
        var references = System.Text.RegularExpressions.Regex.Matches(
            csproj,
            "<ProjectReference\\s+Include=\"([^\"]+)\"",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        var siblings = references
            .Select(match => match.Groups[1].Value)
            .Where(path => path.Contains("ERP.Modules.", StringComparison.OrdinalIgnoreCase)
                && !path.Contains("ERP.Modules.Inventory", StringComparison.OrdinalIgnoreCase))
            .Concat(references
                .Select(match => match.Groups[1].Value)
                .Where(path => path.Contains("ERP.API", StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        Assert.True(
            siblings.Length == 0,
            "ERP.Services.Inventory.csproj must not reference sibling modules or ERP.API; found: "
                + string.Join(", ", siblings));
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ModuloERP.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root (ModuloERP.slnx).");
    }
}