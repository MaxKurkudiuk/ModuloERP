using System.Reflection;
using NetArchTest.Rules;

namespace ERP.ArchitectureTests;

/// <summary>
/// Stage 31 Крок 5 rule 5: controllers stay thin — they call services and
/// validators, never the data layer. Scope note: the rule bans module data
/// access (ERP.Modules.*.Data, i.e. every module DbContext) from controllers.
/// The host's own kernel data (ERP.Core.Data in Auth/Profile) and the
/// messaging admin service are the documented ERP.API-hosts-Core/Messaging
/// patterns, not module-boundary violations — a full "services only"
/// whitelist would also need MediatR/CQRS and DTO-mapping allowances and is
/// deliberately left out until Stage 32/34 service extraction.
/// </summary>
public class ControllerBoundaryTests
{
    private static readonly Assembly ApiAssembly = typeof(ERP.API.Controllers.OrdersController).Assembly;

    [Fact]
    public void Controllers_DoNot_Touch_Module_Data_Layers()
    {
        var forbidden = TestModules.All.Select(m => $"ERP.Modules.{m.Name}.Data").ToArray();

        var result = Types.InAssembly(ApiAssembly)
            .That()
            .ResideInNamespace("ERP.API.Controllers")
            .Should()
            .NotHaveDependencyOnAny(forbidden)
            .GetResult();

        Assert.True(result.IsSuccessful,
            "Architecture rule violation (ERP.API.Controllers): " +
            string.Join(", ", result.FailingTypeNames ?? []));
    }
}
