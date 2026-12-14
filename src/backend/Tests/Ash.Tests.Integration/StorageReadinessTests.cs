using System.Net;
using Ash.Tests.Integration.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Shouldly;

namespace Ash.Tests.Integration;

/// <summary>
/// /health/ready with the storage down: a RustFS container of this test only (the shared one is never stopped). The
/// "storage" check of the API is healthy while RustFS runs and unhealthy once it is stopped, and /health/ready says 503.
/// </summary>
public class StorageReadinessTests(MySqlFixture db) : IntegrationTest(db)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Health_ready_reports_storage_down_when_RustFS_is_stopped()
    {
        await using var storage = new RustFsFixture();
        await storage.InitializeAsync();
        await using var factory = new AshApiFactory(Db, storage: storage.Options);
        using var client = factory.CreateClient();
        var health = factory.Services.GetRequiredService<HealthCheckService>();

        var up = await health.CheckHealthAsync(r => r.Name == "storage", Ct);
        up.Entries["storage"].Status.ShouldBe(HealthStatus.Healthy, up.Entries["storage"].Description);

        await storage.StopAsync();

        var down = await health.CheckHealthAsync(r => r.Name == "storage", Ct);
        down.Entries["storage"].Status.ShouldBe(HealthStatus.Unhealthy);
        down.Entries["storage"].Description.ShouldBe("Storage is not reachable.");
        var ready = await client.GetAsync("/health/ready", Ct);
        ready.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await ready.Content.ReadAsStringAsync(Ct)).ShouldBe("Unhealthy");
    }
}
