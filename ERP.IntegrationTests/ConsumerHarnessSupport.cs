using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 30 Крок 5: minimal container-based MassTransit test harness for the
/// module consumers. Builds a service provider holding the module services
/// under test (real DbContexts on the shared Testcontainers PostgreSQL), adds
/// the consumer(s) and starts the harness. The in-memory transport needs no
/// broker; the bus resolves consumers from the same container (scoped per
/// message, like the real bus), so side effects land in the test database.
/// <para>
/// Disposing the returned provider stops the bus (the harness is registered
/// as an async-disposable singleton and <c>ContainerTestHarness.DisposeAsync</c>
/// stops the hosted services).
/// </para>
/// </summary>
internal static class ConsumerHarnessSupport
{
    public static async Task<ServiceProvider> StartAsync(
        Action<IServiceCollection> registerModuleServices,
        Action<IBusRegistrationConfigurator> registerConsumers)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        registerModuleServices(services);

        // TextWriter.Null keeps the harness console logger quiet; consumer
        // failures surface through the side-effect assertions in the tests.
        services.AddMassTransitTestHarness(TextWriter.Null, registerConsumers);

        var provider = services.BuildServiceProvider();
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        return provider;
    }
}
