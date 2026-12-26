using System.Reflection;
using System.Xml.Linq;
using ERP.Contracts.Common;
using NetArchTest.Rules;

namespace ERP.ArchitectureTests;

/// <summary>
/// Stage 31 Крок 5 rules 3–4: ERP.Contracts stays a pure contract library —
/// no EF Core/MediatR/MassTransit dependencies and no project references at
/// all (ADR 0001: "immutable records of primitives and own DTOs only") — and
/// every integration event inherits the <see cref="IntegrationEvent"/>
/// envelope.
/// </summary>
public class ContractsTests
{
    private static readonly Assembly ContractsAssembly = typeof(IntegrationEvent).Assembly;

    [Fact]
    public void Contracts_DoNot_Depend_On_Infrastructure()
    {
        var result = Types.InAssembly(ContractsAssembly)
            .Should()
            .NotHaveDependencyOnAny("Microsoft.EntityFrameworkCore", "MediatR", "MassTransit")
            .GetResult();

        Assert.True(result.IsSuccessful,
            "Architecture rule violation (ERP.Contracts): " +
            string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Contracts_Have_Zero_Project_References()
    {
        // Zero project/package references (ADR 0001): at runtime no
        // referenced assembly may belong to the solution — nothing starts
        // with "ERP.".
        var solutionRefs = ContractsAssembly.GetReferencedAssemblies()
            .Where(a => a.Name!.StartsWith("ERP.", StringComparison.Ordinal))
            .Select(a => a.Name)
            .ToArray();

        Assert.Empty(solutionRefs);
    }

    [Fact]
    public void Contracts_Csproj_Has_Zero_Package_And_Project_References()
    {
        // ADR 0001: "zero project/package references". The runtime checks
        // above cannot see a package reference whose types stay unused, so
        // parse the csproj itself. Anchor: walk up from the test bin
        // directory to the solution file (stable repo layout).
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ModuloERP.slnx")))
            dir = dir.Parent;

        Assert.NotNull(dir); // the solution anchor must exist
        var csprojPath = Path.Combine(dir!.FullName, "ERP.Contracts", "ERP.Contracts.csproj");
        Assert.True(File.Exists(csprojPath), $"ERP.Contracts.csproj not found at {csprojPath}");

        var doc = XDocument.Load(csprojPath);
        var references = doc.Descendants()
            .Where(e => e.Name.LocalName is "PackageReference" or "ProjectReference")
            .Select(e => $"{e.Name.LocalName}:{e.Attribute("Include")?.Value}")
            .ToArray();

        Assert.Empty(references);
    }

    [Fact]
    public void Every_IntegrationEvent_Inherits_The_Envelope()
    {
        // Rule 4: every *IntegrationEvent contract must derive from the
        // IntegrationEvent envelope so MessageId/OccurredAt/CorrelationId/
        // CausationId travel with each fact. The base itself is excluded.
        var events = ContractsAssembly.GetTypes()
            .Where(t => t is { IsPublic: true, IsAbstract: false }
                        && t.Name.EndsWith("IntegrationEvent", StringComparison.Ordinal)
                        && t != typeof(IntegrationEvent))
            .ToArray();

        Assert.NotEmpty(events); // the suite must actually see the contracts

        var offenders = events
            .Where(t => !typeof(IntegrationEvent).IsAssignableFrom(t))
            .Select(t => t.FullName)
            .ToArray();

        Assert.Empty(offenders);
    }
}
