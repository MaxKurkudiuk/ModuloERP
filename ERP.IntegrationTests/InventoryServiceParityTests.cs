extern alias inventorysvc;

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ERP.Modules.Inventory.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OfficeOpenXml;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 32 Крок 5 (cutover; test plan lines 164/175/176 — the parity suite
/// deferred from Крок 4): the extracted <c>ERP.Services.Inventory</c> host
/// must answer the monolith's inventory endpoints identically before traffic
/// cuts over — same status codes, same JSON shapes/property names, same
/// Ukrainian error texts. Surface: <c>GET /api/warehouses</c>,
/// <c>POST/PUT/DELETE /api/warehouses</c>, <c>GET /api/stocks/{warehouseId}</c>,
/// <c>GET /api/stocks/movements</c>, <c>GET /api/stocks/movements/export</c>
/// (xlsx/csv — the service-host export deferred to Крок 5),
/// <c>POST /api/stocks/adjust</c>, <c>POST /api/stocks/transfer</c>; errors
/// 400/404 (+ the 409 note below), ItemName/ItemCode resolution and the
/// numeric <c>Type</c> enum serialization.
/// </summary>
/// <remarks>
/// Design decisions (per the Крок 5 task):
/// <list type="number">
/// <item>
/// Both hosts run on the SAME fixture database: the monolith through the shared
/// <see cref="TestFixture"/> factory and the service through a second
/// <c>WebApplicationFactory&lt;inventorysvc::Program&gt;</c> (the
/// <see cref="InventoryServiceHostSmokeTests"/> pattern). The inventory schema
/// is shared, so write-side tests create PARALLEL data per host (one warehouse
/// set per side, unique names — the uniqueness constraint forbids identical
/// names) and compare status + JSON structure, never absolute counts.
/// </item>
/// <item>
/// Catalog names: the monolith resolves ItemName/ItemCode in-process
/// (<c>CoreCatalogReader</c> over <c>core."Items"</c>); the service through
/// <c>HttpCatalogReader</c> against <c>Catalog:BaseUrl</c>. WebApplicationFactory
/// hosts the monolith on an in-memory TestServer with no socket, so there is no
/// real monolith address to point at; instead <c>Catalog:BaseUrl</c> targets
/// <see cref="CatalogApiStubServer"/>, a loopback HttpListener that answers
/// <c>GET /api/v1/items</c> from the SAME live <c>core."Items"</c> rows — so
/// both hosts provably resolve the same names from the same data. The reader's
/// auth forwarding and degradation semantics stay covered by
/// <see cref="HttpCatalogReaderDegradationTests"/>.
/// </item>
/// <item>
/// Deep compare via <see cref="JsonNode"/>: property-name sets must match
/// (order-insensitive) and non-volatile values must be equal. Volatile values
/// are ignored by property name: generated ids, timestamps and the per-host
/// warehouse names/ids (parallel data). Ukrainian texts are asserted through
/// parsed JSON (the default ASP.NET Core encoder escapes non-ASCII), never
/// against the raw escaped string.
/// </item>
/// <item>
/// Export: CSV is compared EXACTLY after normalizing the columns that differ
/// by construction (Дата — minute-granularity timestamps written per host;
/// the warehouse-name columns — parallel warehouse names). XLSX is compared at
/// row-content level through EPPlus (binary equality is impossible — the two
/// workbooks embed different names/dates — and EPPlus byte streams are not
/// guaranteed stable); the same volatile columns are normalized.
/// </item>
/// <item>
/// "409 insufficient stock": on these endpoints the plan's 409 does not occur —
/// <c>InventoryService</c> throws <c>InvalidOperationException</c> for adjust/
/// transfer shortfalls, which BOTH hosts map to 400 problem+json
/// ("Invalid operation." + the Ukrainian detail). <c>InsufficientStockException</c>
/// (409) belongs to the Sales order path, unreachable from the inventory
/// endpoints. The parity suite pins the 400 behaviour on both hosts; the 409
/// mapping itself is verified identical in the two
/// <c>ExceptionHandlingMiddleware</c> implementations.
/// </item>
/// <item>
/// Location headers are NOT compared across hosts: <c>CreatedAtAction</c>
/// echoes each host's own route template, so the monolith emits
/// <c>/api/v1/Warehouses/{id}</c> and the service <c>/api/Warehouses/{id}</c>
/// (the /api → /api/v1 rewrite is request-side only). That prefix difference is
/// a routing artifact of the extraction — the gateway rewrites /api/v1/* for
/// the inventory cluster, so gateway clients never observe it — and is noted in
/// the Крок 5 report. The suite asserts only the id suffix and the
/// controller segment (prefix-agnostic, case-insensitive).
/// </item>
/// <item>
/// Isolation: synthetic ids in the 840M range (700-730M consumer, 740-781M
/// finance/delivery/rebuild, 800.0-800.2M read/outbox, 810-830M outbox-flush
/// and 900M synthetic orders are taken); unique warehouse/item names per test;
/// delta assertions throughout. One factory pair per class instance, no
/// container churn.
/// </item>
/// </list>
/// </remarks>
[Collection("integration")]
public class InventoryServiceParityTests(TestFixture fixture) : IAsyncLifetime
{
    private readonly TestFixture _fixture = fixture;

    // Unique per-class queue prefix (Крок 7 isolation convention); the
    // factories are created per test, the DECLAREs stay idempotent.
    private const string ServiceName = "erp-int-inventory-parity";

    // Synthetic ids no other suite uses — identical on both hosts, so the 404
    // problem+json bodies (which embed the id) are fully comparable.
    private const int UnknownWarehouseId = 840_000_001;
    private const int TransferUnknownFromId = 840_000_002;
    private const int StocksUnknownWarehouseId = 840_000_003;
    private const int UnknownItemId = 840_000_004;
    private const int AdjustUnknownWarehouseId = 840_000_005;

    private const string XlsxContentType =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private WebApplicationFactory<inventorysvc::Program> _serviceFactory = null!;
    private HttpClient _serviceClient = null!;
    private CatalogApiStubServer _catalogStub = null!;
    private string _managerToken = null!;

    public async Task InitializeAsync()
    {
        _managerToken = await _fixture.LoginAsManagerAsync();

        // The shared fixture client may carry a stale bearer header from a
        // previous class's test: this class always sets authorization per
        // request, and the anonymous checks need the default cleared.
        _fixture.Client.DefaultRequestHeaders.Authorization = null;

        _catalogStub = new CatalogApiStubServer(_fixture.Factory.Services);
        await _catalogStub.StartAsync();

        _serviceFactory = new WebApplicationFactory<inventorysvc::Program>()
            .WithWebHostBuilder(builder =>
            {
                // Hermetic config — mirrors InventoryServiceHostSmokeTests
                // (same container, same JWT settings, mandatory bus with a
                // unique queue prefix). The catalog reader points at the
                // stub serving the real core."Items" rows (see class header).
                builder.UseSetting("ConnectionStrings:Inventory", _fixture.ConnectionString);
                builder.UseSetting("DatabaseSettings:Password", TestFixture.TestDbPassword);
                builder.UseSetting("JwtSettings:Secret", "integration-test-secret-min-32-chars-000000");
                builder.UseSetting("JwtSettings:Issuer", "ModuloERP.API");
                builder.UseSetting("JwtSettings:Audience", "ModuloERP.Angular");

                builder.UseSetting("Catalog:BaseUrl", _catalogStub.Url);

                builder.UseSetting("Messaging:Mode", "Broker");
                builder.UseSetting("RabbitMq:Enabled", "true");
                builder.UseSetting("RabbitMq:Host", _fixture.RabbitMqHost);
                builder.UseSetting("RabbitMq:Port", _fixture.RabbitMqAmqpPort.ToString());
                builder.UseSetting("RabbitMq:ManagementPort", _fixture.RabbitMqManagementPort.ToString());
                builder.UseSetting("RabbitMq:Username", TestFixture.RabbitMqTestUsername);
                builder.UseSetting("RabbitMq:Password", TestFixture.RabbitMqTestPassword);
                builder.UseSetting("RabbitMq:ServiceName", ServiceName);
                builder.UseSetting("RabbitMq:RetryIntervalsMs:0", "50");
                builder.UseSetting("RabbitMq:RetryIntervalsMs:1", "50");
                builder.UseSetting("RabbitMq:RetryIntervalsMs:2", "50");
            });

        _serviceClient = _serviceFactory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _serviceClient.Dispose();
        await _catalogStub.DisposeAsync();
        await _serviceFactory.DisposeAsync();
    }

    // ------------------------------------------------------------------
    // Warehouses
    // ------------------------------------------------------------------

    [Fact]
    public async Task Warehouses_Create_List_Get_Parity()
    {
        var (monoCreate, monoId, monoName) = await CreateWarehouseAsync(monolith: true, "WH par-m");
        var (svcCreate, svcId, svcName) = await CreateWarehouseAsync(monolith: false, "WH par-s");

        // Create: 201 asserted in the helper; each host echoes ITS OWN values
        // (parallel names), the shared shape is identical.
        Assert.Equal(monoName, monoCreate["name"]?.GetValue<string>());
        Assert.Equal("Тест", monoCreate["location"]?.GetValue<string>());
        Assert.Equal(svcName, svcCreate["name"]?.GetValue<string>());
        Assert.Equal("Тест", svcCreate["location"]?.GetValue<string>());
        AssertJsonParity(monoCreate, svcCreate);

        // GET list: delta-based — locate our row by its unique name in each
        // host's list (the shared suite leaves other warehouses behind).
        var monoList = await MonoAsync(HttpMethod.Get, "/api/warehouses");
        var svcList = await SvcAsync(HttpMethod.Get, "/api/warehouses");
        Assert.Equal(HttpStatusCode.OK, monoList.StatusCode);
        Assert.Equal(HttpStatusCode.OK, svcList.StatusCode);

        var monoRow = FindWarehouse(await JsonAsync(monoList), monoName);
        var svcRow = FindWarehouse(await JsonAsync(svcList), svcName);
        AssertJsonParity(monoRow, svcRow);

        // GET by own id: same status, same shape, same echo.
        var monoGet = await MonoAsync(HttpMethod.Get, $"/api/warehouses/{monoId}");
        var svcGet = await SvcAsync(HttpMethod.Get, $"/api/warehouses/{svcId}");
        Assert.Equal(HttpStatusCode.OK, monoGet.StatusCode);
        Assert.Equal(HttpStatusCode.OK, svcGet.StatusCode);
        AssertJsonParity(await JsonAsync(monoGet), await JsonAsync(svcGet));
    }

    [Fact]
    public async Task Warehouses_Update_Parity()
    {
        var (_, monoId, monoName) = await CreateWarehouseAsync(monolith: true, "WH par-upd-m");
        var (_, svcId, svcName) = await CreateWarehouseAsync(monolith: false, "WH par-upd-s");

        var monoUpdate = await MonoAsync(
            HttpMethod.Put, $"/api/warehouses/{monoId}", new { name = monoName, location = "Львів" });
        var svcUpdate = await SvcAsync(
            HttpMethod.Put, $"/api/warehouses/{svcId}", new { name = svcName, location = "Львів" });

        Assert.Equal(HttpStatusCode.OK, monoUpdate.StatusCode);
        Assert.Equal(HttpStatusCode.OK, svcUpdate.StatusCode);

        var monoBody = await JsonAsync(monoUpdate);
        var svcBody = await JsonAsync(svcUpdate);
        Assert.Equal("Львів", monoBody["location"]?.GetValue<string>());
        Assert.Equal("Львів", svcBody["location"]?.GetValue<string>());
        Assert.Equal(monoName, monoBody["name"]?.GetValue<string>());
        Assert.Equal(svcName, svcBody["name"]?.GetValue<string>());
        AssertJsonParity(monoBody, svcBody);

        // Empty name on update: FluentValidation (UpdateWarehouseDto carries no
        // DataAnnotations, so the action-level validator answers) — the same
        // Ukrainian text on both hosts.
        var monoEmpty = await MonoAsync(
            HttpMethod.Put, $"/api/warehouses/{monoId}", new { name = "", location = "Львів" });
        var svcEmpty = await SvcAsync(
            HttpMethod.Put, $"/api/warehouses/{svcId}", new { name = "", location = "Львів" });
        Assert.Equal(HttpStatusCode.BadRequest, monoEmpty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, svcEmpty.StatusCode);
        var monoEmptyBody = await JsonAsync(monoEmpty);
        AssertJsonParity(monoEmptyBody, await JsonAsync(svcEmpty));
        Assert.Contains("Назва складу не може бути порожньою.", CollectStrings(monoEmptyBody));
    }

    [Fact]
    public async Task Warehouses_UnknownWarehouse_Parity404()
    {
        // PUT/GET/DELETE on a synthetic unknown id — the same id on both
        // hosts, so the problem+json bodies (detail embeds the id) must be
        // byte-for-byte equivalent after parsing.
        var monoPut = await MonoAsync(
            HttpMethod.Put, $"/api/warehouses/{UnknownWarehouseId}",
            new { name = "Привид", location = "Ніде" });
        var svcPut = await SvcAsync(
            HttpMethod.Put, $"/api/warehouses/{UnknownWarehouseId}",
            new { name = "Привид", location = "Ніде" });
        Assert.Equal(HttpStatusCode.NotFound, monoPut.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, svcPut.StatusCode);
        var monoPutBody = await JsonAsync(monoPut);
        AssertJsonParity(monoPutBody, await JsonAsync(svcPut));
        AssertNotFoundProblem(monoPutBody, UnknownWarehouseId);

        var monoGet = await MonoAsync(HttpMethod.Get, $"/api/warehouses/{UnknownWarehouseId}");
        var svcGet = await SvcAsync(HttpMethod.Get, $"/api/warehouses/{UnknownWarehouseId}");
        Assert.Equal(HttpStatusCode.NotFound, monoGet.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, svcGet.StatusCode);
        AssertJsonParity(await JsonAsync(monoGet), await JsonAsync(svcGet));

        var monoDelete = await MonoAsync(HttpMethod.Delete, $"/api/warehouses/{UnknownWarehouseId}");
        var svcDelete = await SvcAsync(HttpMethod.Delete, $"/api/warehouses/{UnknownWarehouseId}");
        Assert.Equal(HttpStatusCode.NotFound, monoDelete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, svcDelete.StatusCode);
        AssertJsonParity(await JsonAsync(monoDelete), await JsonAsync(svcDelete));

        // DELETE own warehouse -> 204, then GET -> 404. The detail text embeds
        // the per-host id, so assert it per side and compare the rest.
        var (_, monoId, _) = await CreateWarehouseAsync(monolith: true, "WH par-del-m");
        var (_, svcId, _) = await CreateWarehouseAsync(monolith: false, "WH par-del-s");

        var monoDeleted = await MonoAsync(HttpMethod.Delete, $"/api/warehouses/{monoId}");
        var svcDeleted = await SvcAsync(HttpMethod.Delete, $"/api/warehouses/{svcId}");
        Assert.Equal(HttpStatusCode.NoContent, monoDeleted.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, svcDeleted.StatusCode);

        var monoGone = await MonoAsync(HttpMethod.Get, $"/api/warehouses/{monoId}");
        var svcGone = await SvcAsync(HttpMethod.Get, $"/api/warehouses/{svcId}");
        Assert.Equal(HttpStatusCode.NotFound, monoGone.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, svcGone.StatusCode);
        var monoGoneBody = await JsonAsync(monoGone);
        var svcGoneBody = await JsonAsync(svcGone);
        Assert.Equal($"Склад з Id={monoId} не знайдено.", monoGoneBody["detail"]?.GetValue<string>());
        Assert.Equal($"Склад з Id={svcId} не знайдено.", svcGoneBody["detail"]?.GetValue<string>());
        AssertJsonParity(monoGoneBody, svcGoneBody, extraIgnore: ["detail"]);
    }

    [Fact]
    public async Task Warehouses_ValidationAndDuplicateName_Parity()
    {
        // Empty name on create: automatic model validation ([Required]/
        // [MinLength] on WarehouseDto) fires before the action on BOTH hosts —
        // same 400, same ValidationProblem shape.
        var monoEmpty = await MonoAsync(
            HttpMethod.Post, "/api/warehouses", new { name = "", location = "Тест" });
        var svcEmpty = await SvcAsync(
            HttpMethod.Post, "/api/warehouses", new { name = "", location = "Тест" });
        Assert.Equal(HttpStatusCode.BadRequest, monoEmpty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, svcEmpty.StatusCode);
        var monoEmptyBody = await JsonAsync(monoEmpty);
        AssertJsonParity(monoEmptyBody, await JsonAsync(svcEmpty));
        Assert.NotEmpty(monoEmptyBody["errors"]!.AsObject());

        // Gibberish name passes the DataAnnotations gate and fails the
        // FluentValidation guard — the Ukrainian text is guaranteed.
        var monoGibber = await MonoAsync(
            HttpMethod.Post, "/api/warehouses", new { name = "qweqwe", location = "Тест" });
        var svcGibber = await SvcAsync(
            HttpMethod.Post, "/api/warehouses", new { name = "qweqwe", location = "Тест" });
        Assert.Equal(HttpStatusCode.BadRequest, monoGibber.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, svcGibber.StatusCode);
        var monoGibberBody = await JsonAsync(monoGibber);
        AssertJsonParity(monoGibberBody, await JsonAsync(svcGibber));
        Assert.Contains("Назва складу виглядає як випадковий набір символів.", CollectStrings(monoGibberBody));

        // Duplicate name across hosts: the inventory schema is shared, so the
        // service's create with the monolith's name must fail — and the
        // monolith's retry produces the IDENTICAL 400 body (same name in the
        // detail). This pins the cutover property that uniqueness survives
        // while both hosts write.
        var duplicateName = $"WH par-dup {Guid.NewGuid():N}";
        var first = await MonoAsync(
            HttpMethod.Post, "/api/warehouses", new { name = duplicateName, location = "Тест" });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var svcDuplicate = await SvcAsync(
            HttpMethod.Post, "/api/warehouses", new { name = duplicateName, location = "Тест" });
        var monoDuplicate = await MonoAsync(
            HttpMethod.Post, "/api/warehouses", new { name = duplicateName, location = "Тест" });
        Assert.Equal(HttpStatusCode.BadRequest, svcDuplicate.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, monoDuplicate.StatusCode);
        var svcDuplicateBody = await JsonAsync(svcDuplicate);
        var monoDuplicateBody = await JsonAsync(monoDuplicate);
        AssertJsonParity(monoDuplicateBody, svcDuplicateBody);
        Assert.Equal(
            $"Склад з назвою '{duplicateName}' вже існує.",
            monoDuplicateBody["detail"]?.GetValue<string>());
    }

    // ------------------------------------------------------------------
    // Adjust
    // ------------------------------------------------------------------

    [Fact]
    public async Task Adjust_ReceiveWriteOff_Parity_ResolvesCatalogNames()
    {
        // The item is created through the monolith catalog endpoint; both hosts
        // must resolve its name/code (in-process CoreCatalogReader vs
        // HttpCatalogReader -> stub -> the same core."Items" row).
        var item = await CreateCatalogItemAsync("Товар паритету");
        var (_, monoId, _) = await CreateWarehouseAsync(monolith: true, "WH par-adj-m");
        var (_, svcId, _) = await CreateWarehouseAsync(monolith: false, "WH par-adj-s");

        var monoReceive = await AdjustAsync(monolith: true, monoId, item.Id, 10);
        var svcReceive = await AdjustAsync(monolith: false, svcId, item.Id, 10);
        Assert.Equal(HttpStatusCode.OK, monoReceive.StatusCode);
        Assert.Equal(HttpStatusCode.OK, svcReceive.StatusCode);

        var monoBody = await JsonAsync(monoReceive);
        var svcBody = await JsonAsync(svcReceive);
        Assert.Equal(item.Id, monoBody["itemId"]?.GetValue<int>());
        Assert.Equal(item.Name, monoBody["itemName"]?.GetValue<string>());
        Assert.Equal(item.Code, monoBody["itemCode"]?.GetValue<string>());
        Assert.Equal(10, monoBody["quantity"]?.GetValue<int>());
        Assert.Equal(10, svcBody["quantity"]?.GetValue<int>());
        Assert.Equal(item.Name, svcBody["itemName"]?.GetValue<string>());
        Assert.Equal(item.Code, svcBody["itemCode"]?.GetValue<string>());
        AssertJsonParity(monoBody, svcBody);

        // The write-off leg: same response shape, remaining quantity.
        var monoWriteOff = await AdjustAsync(monolith: true, monoId, item.Id, -4);
        var svcWriteOff = await AdjustAsync(monolith: false, svcId, item.Id, -4);
        Assert.Equal(HttpStatusCode.OK, monoWriteOff.StatusCode);
        Assert.Equal(HttpStatusCode.OK, svcWriteOff.StatusCode);
        Assert.Equal(6, (await JsonAsync(monoWriteOff))["quantity"]?.GetValue<int>());
        Assert.Equal(6, (await JsonAsync(svcWriteOff))["quantity"]?.GetValue<int>());

        // Delta proof on the shared inventory schema: each side holds its own row.
        Assert.Equal(6, await StockQuantityAsync(monoId, item.Id));
        Assert.Equal(6, await StockQuantityAsync(svcId, item.Id));
    }

    [Fact]
    public async Task Adjust_InsufficientStock_Parity400()
    {
        var item = await CreateCatalogItemAsync("Товар паритету списання");
        var (_, monoId, _) = await CreateWarehouseAsync(monolith: true, "WH par-ins-m");
        var (_, svcId, _) = await CreateWarehouseAsync(monolith: false, "WH par-ins-s");

        // Write-off without stock: InvalidOperationException on both hosts ->
        // 400 problem+json with the SAME Ukrainian detail.
        var monoEmpty = await AdjustAsync(monolith: true, monoId, item.Id, -5);
        var svcEmpty = await AdjustAsync(monolith: false, svcId, item.Id, -5);
        Assert.Equal(HttpStatusCode.BadRequest, monoEmpty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, svcEmpty.StatusCode);
        var monoEmptyBody = await JsonAsync(monoEmpty);
        Assert.Equal("Invalid operation.", monoEmptyBody["title"]?.GetValue<string>());
        Assert.Equal("Недостатньо товару на складі.", monoEmptyBody["detail"]?.GetValue<string>());
        AssertJsonParity(monoEmptyBody, await JsonAsync(svcEmpty));
        Assert.Null(await StockQuantityAsync(monoId, item.Id));
        Assert.Null(await StockQuantityAsync(svcId, item.Id));

        // Partial cover: +3 then a write-off beyond the balance -> same 400,
        // stock untouched (atomicity).
        await AdjustAsync(monolith: true, monoId, item.Id, 3);
        await AdjustAsync(monolith: false, svcId, item.Id, 3);
        var monoShort = await AdjustAsync(monolith: true, monoId, item.Id, -10);
        var svcShort = await AdjustAsync(monolith: false, svcId, item.Id, -10);
        Assert.Equal(HttpStatusCode.BadRequest, monoShort.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, svcShort.StatusCode);
        var monoShortBody = await JsonAsync(monoShort);
        Assert.Equal("Недостатньо товару на складі.", monoShortBody["detail"]?.GetValue<string>());
        AssertJsonParity(monoShortBody, await JsonAsync(svcShort));
        Assert.Equal(3, await StockQuantityAsync(monoId, item.Id));
        Assert.Equal(3, await StockQuantityAsync(svcId, item.Id));

        // Unknown warehouse on adjust: 404 with the identical Ukrainian text.
        var monoUnknown = await AdjustAsync(monolith: true, AdjustUnknownWarehouseId, item.Id, 1);
        var svcUnknown = await AdjustAsync(monolith: false, AdjustUnknownWarehouseId, item.Id, 1);
        Assert.Equal(HttpStatusCode.NotFound, monoUnknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, svcUnknown.StatusCode);
        var monoUnknownBody = await JsonAsync(monoUnknown);
        AssertJsonParity(monoUnknownBody, await JsonAsync(svcUnknown));
        AssertNotFoundProblem(monoUnknownBody, AdjustUnknownWarehouseId);
    }

    // ------------------------------------------------------------------
    // Transfer
    // ------------------------------------------------------------------

    [Fact]
    public async Task Transfer_Parity_MovesUnits_And_RejectsInvalidRequests()
    {
        var item = await CreateCatalogItemAsync("Товар паритету трансфер");
        var (_, monoFromId, _) = await CreateWarehouseAsync(monolith: true, "WH par-tr-m-from");
        var (_, monoToId, _) = await CreateWarehouseAsync(monolith: true, "WH par-tr-m-to");
        var (_, svcFromId, _) = await CreateWarehouseAsync(monolith: false, "WH par-tr-s-from");
        var (_, svcToId, _) = await CreateWarehouseAsync(monolith: false, "WH par-tr-s-to");

        await AdjustAsync(monolith: true, monoFromId, item.Id, 10);
        await AdjustAsync(monolith: false, svcFromId, item.Id, 10);

        // Happy path: same status/shape; the response carries the SOURCE
        // remainder (10 - 4 = 6) on both hosts; both legs land in the DB.
        var monoTransfer = await TransferAsync(
            monolith: true, monoFromId, monoToId, item.Id, 4);
        var svcTransfer = await TransferAsync(
            monolith: false, svcFromId, svcToId, item.Id, 4);
        Assert.Equal(HttpStatusCode.OK, monoTransfer.StatusCode);
        Assert.Equal(HttpStatusCode.OK, svcTransfer.StatusCode);
        var monoBody = await JsonAsync(monoTransfer);
        var svcBody = await JsonAsync(svcTransfer);
        Assert.Equal(6, monoBody["quantity"]?.GetValue<int>());
        Assert.Equal(6, svcBody["quantity"]?.GetValue<int>());
        Assert.Equal(item.Name, monoBody["itemName"]?.GetValue<string>());
        Assert.Equal(item.Code, monoBody["itemCode"]?.GetValue<string>());
        AssertJsonParity(monoBody, svcBody);
        Assert.Equal(6, await StockQuantityAsync(monoFromId, item.Id));
        Assert.Equal(4, await StockQuantityAsync(monoToId, item.Id));
        Assert.Equal(6, await StockQuantityAsync(svcFromId, item.Id));
        Assert.Equal(4, await StockQuantityAsync(svcToId, item.Id));

        // Insufficient stock: 400 with the identical Ukrainian detail, and
        // atomicity — both legs untouched on both hosts.
        var monoShort = await TransferAsync(monolith: true, monoFromId, monoToId, item.Id, 100);
        var svcShort = await TransferAsync(monolith: false, svcFromId, svcToId, item.Id, 100);
        Assert.Equal(HttpStatusCode.BadRequest, monoShort.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, svcShort.StatusCode);
        var monoShortBody = await JsonAsync(monoShort);
        Assert.Equal("Недостатньо товару на складі для переміщення.", monoShortBody["detail"]?.GetValue<string>());
        AssertJsonParity(monoShortBody, await JsonAsync(svcShort));
        Assert.Equal(6, await StockQuantityAsync(monoFromId, item.Id));
        Assert.Equal(4, await StockQuantityAsync(monoToId, item.Id));
        Assert.Equal(6, await StockQuantityAsync(svcFromId, item.Id));
        Assert.Equal(4, await StockQuantityAsync(svcToId, item.Id));

        // Unknown source warehouse: 404 with the identical Ukrainian text.
        var monoUnknown = await TransferAsync(monolith: true, TransferUnknownFromId, monoToId, item.Id, 1);
        var svcUnknown = await TransferAsync(monolith: false, TransferUnknownFromId, svcToId, item.Id, 1);
        Assert.Equal(HttpStatusCode.NotFound, monoUnknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, svcUnknown.StatusCode);
        var monoUnknownBody = await JsonAsync(monoUnknown);
        AssertJsonParity(monoUnknownBody, await JsonAsync(svcUnknown));
        AssertNotFoundProblem(monoUnknownBody, TransferUnknownFromId);

        // Negative quantity: the transfer validator rejects it — same
        // ValidationProblem, same Ukrainian message, on both hosts.
        var monoNegative = await TransferAsync(monolith: true, monoFromId, monoToId, item.Id, -1);
        var svcNegative = await TransferAsync(monolith: false, svcFromId, svcToId, item.Id, -1);
        Assert.Equal(HttpStatusCode.BadRequest, monoNegative.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, svcNegative.StatusCode);
        var monoNegativeBody = await JsonAsync(monoNegative);
        AssertJsonParity(monoNegativeBody, await JsonAsync(svcNegative));
        Assert.Contains("Кількість має бути більшою за нуль.", CollectStrings(monoNegativeBody));

        // Same warehouse on both legs: same rejection on both hosts.
        var monoSame = await TransferAsync(monolith: true, monoFromId, monoFromId, item.Id, 1);
        var svcSame = await TransferAsync(monolith: false, svcFromId, svcFromId, item.Id, 1);
        Assert.Equal(HttpStatusCode.BadRequest, monoSame.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, svcSame.StatusCode);
        var monoSameBody = await JsonAsync(monoSame);
        AssertJsonParity(monoSameBody, await JsonAsync(svcSame));
        Assert.Contains("Склади відправник і отримувач мають відрізнятися.", CollectStrings(monoSameBody));
    }

    // ------------------------------------------------------------------
    // Read side
    // ------------------------------------------------------------------

    [Fact]
    public async Task GetStockLevels_Parity_Rows_404_Empty()
    {
        var item = await CreateCatalogItemAsync("Товар паритету залишків");
        var (_, monoId, _) = await CreateWarehouseAsync(monolith: true, "WH par-lvl-m");
        var (_, svcId, _) = await CreateWarehouseAsync(monolith: false, "WH par-lvl-s");
        var (_, monoEmptyId, _) = await CreateWarehouseAsync(monolith: true, "WH par-lvl-empty-m");
        var (_, svcEmptyId, _) = await CreateWarehouseAsync(monolith: false, "WH par-lvl-empty-s");

        await AdjustAsync(monolith: true, monoId, item.Id, 5);
        await AdjustAsync(monolith: false, svcId, item.Id, 5);

        // Rows: the monolith answers from the projected Analytics read model
        // (names snapshotted from ItemReadModels), the service reads
        // inventory."Stocks" live through HttpCatalogReader — same values.
        var monoLevels = await MonoAsync(HttpMethod.Get, $"/api/stocks/{monoId}");
        var svcLevels = await SvcAsync(HttpMethod.Get, $"/api/stocks/{svcId}");
        Assert.Equal(HttpStatusCode.OK, monoLevels.StatusCode);
        Assert.Equal(HttpStatusCode.OK, svcLevels.StatusCode);
        var monoArray = (await JsonAsync(monoLevels)).AsArray();
        var svcArray = (await JsonAsync(svcLevels)).AsArray();
        Assert.Single(monoArray);
        Assert.Single(svcArray);
        Assert.Equal(item.Id, monoArray[0]!["itemId"]?.GetValue<int>());
        Assert.Equal(5, monoArray[0]!["quantity"]?.GetValue<int>());
        Assert.Equal(item.Name, monoArray[0]!["itemName"]?.GetValue<string>());
        Assert.Equal(item.Code, monoArray[0]!["itemCode"]?.GetValue<string>());
        Assert.Equal(5, svcArray[0]!["quantity"]?.GetValue<int>());
        Assert.Equal(item.Name, svcArray[0]!["itemName"]?.GetValue<string>());
        Assert.Equal(item.Code, svcArray[0]!["itemCode"]?.GetValue<string>());
        AssertJsonParity(monoArray, svcArray);

        // Empty warehouse (exists, no stock): 200 + empty list on both hosts —
        // never a 404.
        var monoEmpty = await MonoAsync(HttpMethod.Get, $"/api/stocks/{monoEmptyId}");
        var svcEmpty = await SvcAsync(HttpMethod.Get, $"/api/stocks/{svcEmptyId}");
        Assert.Equal(HttpStatusCode.OK, monoEmpty.StatusCode);
        Assert.Equal(HttpStatusCode.OK, svcEmpty.StatusCode);
        Assert.Empty((await JsonAsync(monoEmpty)).AsArray());
        Assert.Empty((await JsonAsync(svcEmpty)).AsArray());

        // Unknown warehouse: the 404 gate with the identical Ukrainian text.
        var monoUnknown = await MonoAsync(HttpMethod.Get, $"/api/stocks/{StocksUnknownWarehouseId}");
        var svcUnknown = await SvcAsync(HttpMethod.Get, $"/api/stocks/{StocksUnknownWarehouseId}");
        Assert.Equal(HttpStatusCode.NotFound, monoUnknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, svcUnknown.StatusCode);
        var monoUnknownBody = await JsonAsync(monoUnknown);
        AssertJsonParity(monoUnknownBody, await JsonAsync(svcUnknown));
        AssertNotFoundProblem(monoUnknownBody, StocksUnknownWarehouseId);
    }

    [Fact]
    public async Task GetMovements_Parity_Paging_Order_Filters()
    {
        var item = await CreateCatalogItemAsync("Товар паритету рухів");
        var (_, monoFromId, _) = await CreateWarehouseAsync(monolith: true, "WH par-mv-m-from");
        var (_, monoToId, _) = await CreateWarehouseAsync(monolith: true, "WH par-mv-m-to");
        var (_, svcFromId, _) = await CreateWarehouseAsync(monolith: false, "WH par-mv-s-from");
        var (_, svcToId, _) = await CreateWarehouseAsync(monolith: false, "WH par-mv-s-to");

        // Identical write sequence per host: receive, write-off, transfer.
        await SeedMovementHistoryAsync(monolith: true, monoFromId, monoToId, item.Id);
        await SeedMovementHistoryAsync(monolith: false, svcFromId, svcToId, item.Id);

        // Source side: 3 movements (the transfer belongs to both sides'
        // history), newest first, Type serialized as a NUMBER on both hosts.
        var monoMovements = await MonoAsync(
            HttpMethod.Get, $"/api/stocks/movements?warehouseId={monoFromId}");
        var svcMovements = await SvcAsync(
            HttpMethod.Get, $"/api/stocks/movements?warehouseId={svcFromId}");
        Assert.Equal(HttpStatusCode.OK, monoMovements.StatusCode);
        Assert.Equal(HttpStatusCode.OK, svcMovements.StatusCode);

        var monoPage = await JsonAsync(monoMovements);
        var svcPage = await JsonAsync(svcMovements);
        Assert.Equal(3, monoPage["totalCount"]?.GetValue<int>());
        Assert.Equal(3, svcPage["totalCount"]?.GetValue<int>());
        Assert.Equal(1, monoPage["page"]?.GetValue<int>());
        Assert.Equal(20, monoPage["pageSize"]?.GetValue<int>());
        AssertJsonParity(monoPage, svcPage);

        AssertMovementOrder(monoPage["items"]!.AsArray());
        AssertMovementOrder(svcPage["items"]!.AsArray());

        // Target side: only the transfer leg.
        var monoTarget = await MonoAsync(
            HttpMethod.Get, $"/api/stocks/movements?warehouseId={monoToId}");
        var svcTarget = await SvcAsync(
            HttpMethod.Get, $"/api/stocks/movements?warehouseId={svcToId}");
        Assert.Equal(1, (await JsonAsync(monoTarget))["totalCount"]?.GetValue<int>());
        Assert.Equal(1, (await JsonAsync(svcTarget))["totalCount"]?.GetValue<int>());

        // Type filter: the numeric enum binds and filters identically.
        var monoType = await MonoAsync(
            HttpMethod.Get, $"/api/stocks/movements?warehouseId={monoFromId}&type=2");
        var svcType = await SvcAsync(
            HttpMethod.Get, $"/api/stocks/movements?warehouseId={svcFromId}&type=2");
        var monoTypePage = await JsonAsync(monoType);
        var svcTypePage = await JsonAsync(svcType);
        Assert.Equal(1, monoTypePage["totalCount"]?.GetValue<int>());
        Assert.Equal(1, svcTypePage["totalCount"]?.GetValue<int>());
        Assert.Equal(2, monoTypePage["items"]!.AsArray()[0]!["type"]?.GetValue<int>());
        Assert.Equal(2, svcTypePage["items"]!.AsArray()[0]!["type"]?.GetValue<int>());

        // Paging clamps: Page < 1 -> 1, PageSize > 100 -> 100 on both hosts.
        var monoClamp = await MonoAsync(
            HttpMethod.Get, $"/api/stocks/movements?warehouseId={monoFromId}&page=0&pageSize=1000");
        var svcClamp = await SvcAsync(
            HttpMethod.Get, $"/api/stocks/movements?warehouseId={svcFromId}&page=0&pageSize=1000");
        var monoClampPage = await JsonAsync(monoClamp);
        var svcClampPage = await JsonAsync(svcClamp);
        Assert.Equal(1, monoClampPage["page"]?.GetValue<int>());
        Assert.Equal(1, svcClampPage["page"]?.GetValue<int>());
        Assert.Equal(100, monoClampPage["pageSize"]?.GetValue<int>());
        Assert.Equal(100, svcClampPage["pageSize"]?.GetValue<int>());
        Assert.Equal(3, monoClampPage["items"]!.AsArray().Count);
        Assert.Equal(3, svcClampPage["items"]!.AsArray().Count);

        // Date bounds: the far future matches nothing; BARE frontend dates
        // (no offset) must not 500 (EnsureUtc parity) and match everything.
        var monoFuture = await MonoAsync(
            HttpMethod.Get, $"/api/stocks/movements?warehouseId={monoFromId}&fromDate=2999-01-01T00:00:00Z");
        var svcFuture = await SvcAsync(
            HttpMethod.Get, $"/api/stocks/movements?warehouseId={svcFromId}&fromDate=2999-01-01T00:00:00Z");
        Assert.Equal(0, (await JsonAsync(monoFuture))["totalCount"]?.GetValue<int>());
        Assert.Equal(0, (await JsonAsync(svcFuture))["totalCount"]?.GetValue<int>());

        var monoBare = await MonoAsync(
            HttpMethod.Get,
            $"/api/stocks/movements?warehouseId={monoFromId}&fromDate=2020-01-01T00:00:00&toDate=2999-12-31T23:59:59");
        var svcBare = await SvcAsync(
            HttpMethod.Get,
            $"/api/stocks/movements?warehouseId={svcFromId}&fromDate=2020-01-01T00:00:00&toDate=2999-12-31T23:59:59");
        Assert.Equal(HttpStatusCode.OK, monoBare.StatusCode);
        Assert.Equal(HttpStatusCode.OK, svcBare.StatusCode);
        Assert.Equal(3, (await JsonAsync(monoBare))["totalCount"]?.GetValue<int>());
        Assert.Equal(3, (await JsonAsync(svcBare))["totalCount"]?.GetValue<int>());

        // Anonymous: 401 on both hosts (no default bearer headers — cleared
        // in InitializeAsync).
        var monoAnonymous = await _fixture.Client.GetAsync("/api/stocks/movements");
        var svcAnonymous = await _serviceClient.GetAsync("/api/stocks/movements");
        Assert.Equal(HttpStatusCode.Unauthorized, monoAnonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, svcAnonymous.StatusCode);
    }

    // ------------------------------------------------------------------
    // Export (the service-host export deferred from Крок 4 to Крок 5)
    // ------------------------------------------------------------------

    [Fact]
    public async Task ExportMovements_Parity_CsvAndXlsx()
    {
        var item = await CreateCatalogItemAsync("Товар паритету експорту");
        var (_, monoFromId, _) = await CreateWarehouseAsync(monolith: true, "WH par-exp-m-from");
        var (_, monoToId, _) = await CreateWarehouseAsync(monolith: true, "WH par-exp-m-to");
        var (_, svcFromId, _) = await CreateWarehouseAsync(monolith: false, "WH par-exp-s-from");
        var (_, svcToId, _) = await CreateWarehouseAsync(monolith: false, "WH par-exp-s-to");

        await SeedMovementHistoryAsync(monolith: true, monoFromId, monoToId, item.Id);
        await SeedMovementHistoryAsync(monolith: false, svcFromId, svcToId, item.Id);

        // CSV: same status/content-type/disposition; the two texts are equal
        // after normalizing the by-construction-different columns (Дата +
        // warehouse names) — see the class header.
        var monoCsv = await MonoAsync(
            HttpMethod.Get, $"/api/stocks/movements/export?format=csv&warehouseId={monoFromId}");
        var svcCsv = await SvcAsync(
            HttpMethod.Get, $"/api/stocks/movements/export?format=csv&warehouseId={svcFromId}");
        Assert.Equal(HttpStatusCode.OK, monoCsv.StatusCode);
        Assert.Equal(HttpStatusCode.OK, svcCsv.StatusCode);
        Assert.Equal("text/csv", monoCsv.Content.Headers.ContentType?.MediaType);
        Assert.Equal("text/csv", svcCsv.Content.Headers.ContentType?.MediaType);
        Assert.Contains("stock-movements.csv", monoCsv.Content.Headers.ContentDisposition?.ToString() ?? string.Empty);
        Assert.Contains("stock-movements.csv", svcCsv.Content.Headers.ContentDisposition?.ToString() ?? string.Empty);

        var monoCsvBytes = await monoCsv.Content.ReadAsByteArrayAsync();
        var svcCsvBytes = await svcCsv.Content.ReadAsByteArrayAsync();
        AssertCsvBom(monoCsvBytes);
        AssertCsvBom(svcCsvBytes);
        var monoCsvText = Encoding.UTF8.GetString(monoCsvBytes);
        var svcCsvText = Encoding.UTF8.GetString(svcCsvBytes);
        Assert.Contains(
            "Дата;Тип;Код товару;Товар;Кількість;Склад-джерело;Склад призначення;Хто створив;Посилання",
            monoCsvText);
        Assert.Equal(NormalizeCsv(monoCsvText), NormalizeCsv(svcCsvText));

        // Per-side row content: newest first (transfer, write-off, receive),
        // Ukrainian type labels, the shared item code/name and the caller.
        var monoLines = monoCsvText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var svcLines = svcCsvText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, monoLines.Length); // header + 3 rows
        Assert.Equal(4, svcLines.Length);
        Assert.Contains("Переміщення", monoLines[1]);
        Assert.Contains("Списання", monoLines[2]);
        Assert.Contains("Оприбуткування", monoLines[3]);
        Assert.Contains("Переміщення", svcLines[1]);
        Assert.Contains("Списання", svcLines[2]);
        Assert.Contains("Оприбуткування", svcLines[3]);
        foreach (var lines in new[] { monoLines, svcLines })
        {
            Assert.Contains(item.Code, string.Join('\n', lines));
            Assert.Contains("Тест Менеджер", string.Join('\n', lines));
        }

        // XLSX: same status/content-type/disposition + PK magic; row content
        // compared through EPPlus (binary equality is impossible — different
        // names/dates — and EPPlus bytes are not guaranteed stable).
        var monoXlsx = await MonoAsync(
            HttpMethod.Get, $"/api/stocks/movements/export?format=xlsx&warehouseId={monoFromId}");
        var svcXlsx = await SvcAsync(
            HttpMethod.Get, $"/api/stocks/movements/export?format=xlsx&warehouseId={svcFromId}");
        Assert.Equal(HttpStatusCode.OK, monoXlsx.StatusCode);
        Assert.Equal(HttpStatusCode.OK, svcXlsx.StatusCode);
        Assert.Equal(XlsxContentType, monoXlsx.Content.Headers.ContentType?.MediaType);
        Assert.Equal(XlsxContentType, svcXlsx.Content.Headers.ContentType?.MediaType);
        Assert.Contains("stock-movements.xlsx", monoXlsx.Content.Headers.ContentDisposition?.ToString() ?? string.Empty);
        Assert.Contains("stock-movements.xlsx", svcXlsx.Content.Headers.ContentDisposition?.ToString() ?? string.Empty);

        var monoXlsxBytes = await monoXlsx.Content.ReadAsByteArrayAsync();
        var svcXlsxBytes = await svcXlsx.Content.ReadAsByteArrayAsync();
        Assert.NotEmpty(monoXlsxBytes);
        Assert.NotEmpty(svcXlsxBytes);
        Assert.Equal((byte)'P', monoXlsxBytes[0]); // ZIP container magic
        Assert.Equal((byte)'K', monoXlsxBytes[1]);
        Assert.Equal((byte)'P', svcXlsxBytes[0]);
        Assert.Equal((byte)'K', svcXlsxBytes[1]);

        var monoRows = ReadXlsxRows(monoXlsxBytes);
        var svcRows = ReadXlsxRows(svcXlsxBytes);
        Assert.Equal(monoRows.Count, svcRows.Count); // header + 3 rows
        Assert.Equal(4, monoRows.Count);
        foreach (var (monoRow, svcRow) in monoRows.Zip(svcRows))
            Assert.Equal(monoRow, svcRow);

        // Unknown format: 400 ValidationProblem with the identical Ukrainian
        // message on both hosts (missing format included).
        var monoBad = await MonoAsync(HttpMethod.Get, "/api/stocks/movements/export?format=pdf");
        var svcBad = await SvcAsync(HttpMethod.Get, "/api/stocks/movements/export?format=pdf");
        Assert.Equal(HttpStatusCode.BadRequest, monoBad.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, svcBad.StatusCode);
        var monoBadBody = await JsonAsync(monoBad);
        AssertJsonParity(monoBadBody, await JsonAsync(svcBad));
        Assert.Contains(
            "Непідтримуваний формат експорту. Дозволені значення: xlsx, csv.",
            CollectStrings(monoBadBody));

        var monoMissing = await MonoAsync(HttpMethod.Get, "/api/stocks/movements/export");
        var svcMissing = await SvcAsync(HttpMethod.Get, "/api/stocks/movements/export");
        Assert.Equal(HttpStatusCode.BadRequest, monoMissing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, svcMissing.StatusCode);
        AssertJsonParity(await JsonAsync(monoMissing), await JsonAsync(svcMissing));
    }

    [Fact]
    public async Task UnknownItem_Fallback_Parity()
    {
        // A synthetic item id that exists in no catalog: both hosts must
        // degrade to "—" on the write/GET responses and to empty cells in the
        // export (the export's documented fallback is string.Empty, not "—").
        var (_, monoId, _) = await CreateWarehouseAsync(monolith: true, "WH par-unk-m");
        var (_, svcId, _) = await CreateWarehouseAsync(monolith: false, "WH par-unk-s");

        var monoAdjust = await AdjustAsync(monolith: true, monoId, UnknownItemId, 5);
        var svcAdjust = await AdjustAsync(monolith: false, svcId, UnknownItemId, 5);
        Assert.Equal(HttpStatusCode.OK, monoAdjust.StatusCode);
        Assert.Equal(HttpStatusCode.OK, svcAdjust.StatusCode);
        var monoAdjustBody = await JsonAsync(monoAdjust);
        var svcAdjustBody = await JsonAsync(svcAdjust);
        Assert.Equal("—", monoAdjustBody["itemName"]?.GetValue<string>());
        Assert.Equal("—", monoAdjustBody["itemCode"]?.GetValue<string>());
        Assert.Equal("—", svcAdjustBody["itemName"]?.GetValue<string>());
        Assert.Equal("—", svcAdjustBody["itemCode"]?.GetValue<string>());
        AssertJsonParity(monoAdjustBody, svcAdjustBody);

        // GET movements: "—" on both hosts (Analytics snapshot fallback vs
        // the service reader's fallback).
        var monoMovements = await MonoAsync(
            HttpMethod.Get, $"/api/stocks/movements?warehouseId={monoId}");
        var svcMovements = await SvcAsync(
            HttpMethod.Get, $"/api/stocks/movements?warehouseId={svcId}");
        Assert.Equal(HttpStatusCode.OK, monoMovements.StatusCode);
        Assert.Equal(HttpStatusCode.OK, svcMovements.StatusCode);
        var monoRow = (await JsonAsync(monoMovements))["items"]!.AsArray()[0]!;
        var svcRow = (await JsonAsync(svcMovements))["items"]!.AsArray()[0]!;
        Assert.Equal("—", monoRow["itemName"]?.GetValue<string>());
        Assert.Equal("—", monoRow["itemCode"]?.GetValue<string>());
        Assert.Equal("—", svcRow["itemName"]?.GetValue<string>());
        Assert.Equal("—", svcRow["itemCode"]?.GetValue<string>());
        AssertJsonParity(monoRow, svcRow);

        // GET stock levels: same "—" contract.
        var monoLevels = await MonoAsync(HttpMethod.Get, $"/api/stocks/{monoId}");
        var svcLevels = await SvcAsync(HttpMethod.Get, $"/api/stocks/{svcId}");
        Assert.Equal("—", (await JsonAsync(monoLevels)).AsArray()[0]!["itemName"]?.GetValue<string>());
        Assert.Equal("—", (await JsonAsync(svcLevels)).AsArray()[0]!["itemCode"]?.GetValue<string>());

        // Export CSV: the item columns are EMPTY (not "—") on both hosts.
        var monoCsv = await MonoAsync(
            HttpMethod.Get, $"/api/stocks/movements/export?format=csv&warehouseId={monoId}");
        var svcCsv = await SvcAsync(
            HttpMethod.Get, $"/api/stocks/movements/export?format=csv&warehouseId={svcId}");
        Assert.Equal(HttpStatusCode.OK, monoCsv.StatusCode);
        Assert.Equal(HttpStatusCode.OK, svcCsv.StatusCode);
        var monoCsvText = Encoding.UTF8.GetString(await monoCsv.Content.ReadAsByteArrayAsync());
        var svcCsvText = Encoding.UTF8.GetString(await svcCsv.Content.ReadAsByteArrayAsync());
        var monoFields = monoCsvText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries)[1].Split(';');
        var svcFields = svcCsvText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries)[1].Split(';');
        Assert.Equal(string.Empty, monoFields[2]); // Код товару
        Assert.Equal(string.Empty, monoFields[3]); // Товар
        Assert.Equal(string.Empty, svcFields[2]);
        Assert.Equal(string.Empty, svcFields[3]);
        Assert.Equal(NormalizeCsv(monoCsvText), NormalizeCsv(svcCsvText));
    }

    // ------------------------------------------------------------------
    // Helpers — HTTP
    // ------------------------------------------------------------------

    private async Task<HttpResponseMessage> MonoAsync(HttpMethod method, string url, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _managerToken);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await _fixture.Client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> SvcAsync(HttpMethod method, string url, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _managerToken);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await _serviceClient.SendAsync(request);
    }

    private static async Task<JsonNode> JsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return JsonNode.Parse(text)
            ?? throw new InvalidOperationException($"Response body parsed to null: {text}");
    }

    private async Task<(JsonNode Body, int Id, string Name)> CreateWarehouseAsync(bool monolith, string prefix)
    {
        var name = $"{prefix} {Guid.NewGuid():N}";
        var response = monolith
            ? await MonoAsync(HttpMethod.Post, "/api/warehouses", new { name, location = "Тест" })
            : await SvcAsync(HttpMethod.Post, "/api/warehouses", new { name, location = "Тест" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonAsync(response);
        var id = body["id"]!.GetValue<int>();

        // Location header: ends with the new id on both hosts. The hosts
        // legitimately differ in the prefix — the monolith renders its
        // /api/v1/[controller] template, the service its bare /api/[controller]
        // route (CreatedAtAction echoes the attribute template; the
        // /api -> /api/v1 rewrite is request-side only). This is a routing
        // artifact of the extraction, NOT a JSON/status parity break — the
        // gateway rewrites /api/v1/* for the inventory cluster, so gateway
        // clients never observe the difference (Крок 5 report). Hence: assert
        // the controller segment case-insensitively, prefix-agnostically, and
        // never compare Location across hosts.
        var location = response.Headers.Location?.ToString() ?? string.Empty;
        Assert.EndsWith($"/{id}", location);
        Assert.Matches(@"^https?://[^/]+/api/(v1/)?[Ww]arehouses/\d+$", location);

        return (body, id, name);
    }

    private async Task<(int Id, string Code, string Name)> CreateCatalogItemAsync(string name)
    {
        var code = $"SKU-PAR-{Guid.NewGuid():N}";
        var response = await MonoAsync(
            HttpMethod.Post, "/api/items", new { code, name, basePrice = 10m });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonAsync(response);
        return (body["id"]!.GetValue<int>(), code, name);
    }

    private async Task<HttpResponseMessage> AdjustAsync(
        bool monolith, int warehouseId, int itemId, int quantity)
        => monolith
            ? await MonoAsync(HttpMethod.Post, "/api/stocks/adjust",
                new { warehouseId, itemId, quantity })
            : await SvcAsync(HttpMethod.Post, "/api/stocks/adjust",
                new { warehouseId, itemId, quantity });

    private async Task<HttpResponseMessage> TransferAsync(
        bool monolith, int fromWarehouseId, int toWarehouseId, int itemId, int quantity)
        => monolith
            ? await MonoAsync(HttpMethod.Post, "/api/stocks/transfer",
                new { fromWarehouseId, toWarehouseId, itemId, quantity })
            : await SvcAsync(HttpMethod.Post, "/api/stocks/transfer",
                new { fromWarehouseId, toWarehouseId, itemId, quantity });

    /// <summary>Receive +10, write-off -4, transfer 3 — the shared write sequence.</summary>
    private async Task SeedMovementHistoryAsync(bool monolith, int fromId, int toId, int itemId)
    {
        var receive = await AdjustAsync(monolith, fromId, itemId, 10);
        Assert.Equal(HttpStatusCode.OK, receive.StatusCode);
        var writeOff = await AdjustAsync(monolith, fromId, itemId, -4);
        Assert.Equal(HttpStatusCode.OK, writeOff.StatusCode);
        var transfer = await TransferAsync(monolith, fromId, toId, itemId, 3);
        Assert.Equal(HttpStatusCode.OK, transfer.StatusCode);
    }

    // ------------------------------------------------------------------
    // Helpers — data access / comparison
    // ------------------------------------------------------------------

    private async Task<int?> StockQuantityAsync(int warehouseId, int itemId)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var stock = await db.Stocks.AsNoTracking()
            .SingleOrDefaultAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
        return stock?.Quantity;
    }

    /// <summary>
    /// Volatile JSON property names: existence is still compared (shape
    /// parity), values are skipped because they differ by construction —
    /// generated ids, per-host timestamps, the per-host warehouse names/ids.
    /// Also volatile by nature of being per-request/per-host diagnostics:
    /// <c>traceId</c> (ValidationProblemDetails carries the W3C trace of the
    /// CURRENT request — two requests never share it, even on one host) and
    /// <c>instance</c> (the request path — the /api/v1 vs /api prefix and the
    /// per-host ids differ, the same routing-artifact family as Location).
    /// </summary>
    private static readonly HashSet<string> VolatileJsonProperties = new(StringComparer.Ordinal)
    {
        "id",
        "name",
        "sourceWarehouseId", "targetWarehouseId",
        "warehouseName", "sourceWarehouseName", "targetWarehouseName",
        "createdAt", "updatedAt", "projectedAt", "occurredAt",
        "traceId", "instance",
    };

    /// <summary>
    /// Deep-compares two JSON values: object property-name sets must be equal
    /// (order-insensitive), array lengths equal, primitives equal. Properties
    /// named in <see cref="VolatileJsonProperties"/> (plus <paramref name="extraIgnore"/>)
    /// are existence-checked but their values skipped.
    /// </summary>
    private static void AssertJsonParity(
        JsonNode? expected, JsonNode? actual,
        string path = "$", string[]? extraIgnore = null)
    {
        if (expected is null || actual is null)
        {
            Assert.True(
                expected is null && actual is null,
                $"null mismatch at {path}: monolith={expected?.ToJsonString() ?? "null"}, " +
                $"service={actual?.ToJsonString() ?? "null"}");
            return;
        }

        if (expected is JsonObject expectedObject)
        {
            Assert.True(actual is JsonObject, $"type mismatch at {path}: " +
                $"monolith=object, service={Describe(actual)}");
            var expectedNames = expectedObject.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
            var actualNames = actual.AsObject().Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
            Assert.True(
                expectedNames.SetEquals(actualNames),
                $"property names differ at {path}: monolith=[{string.Join(", ", expectedNames.OrderBy(n => n))}] " +
                $"service=[{string.Join(", ", actualNames.OrderBy(n => n))}]");
            foreach (var (key, expectedValue) in expectedObject)
            {
                if (VolatileJsonProperties.Contains(key) || extraIgnore?.Contains(key) == true)
                    continue;
                AssertJsonParity(expectedValue, actual[key], $"{path}.{key}", extraIgnore);
            }
            return;
        }

        if (expected is JsonArray expectedArray)
        {
            Assert.True(actual is JsonArray, $"type mismatch at {path}: " +
                $"monolith=array, service={Describe(actual)}");
            var actualArray = actual.AsArray();
            Assert.Equal(expectedArray.Count, actualArray.Count);
            for (var i = 0; i < expectedArray.Count; i++)
                AssertJsonParity(expectedArray[i], actualArray[i], $"{path}[{i}]", extraIgnore);
            return;
        }

        // Primitives: both sides must carry a JsonValue of the same kind.
        Assert.True(
            expected is JsonValue && actual is JsonValue,
            $"type mismatch at {path}: monolith={Describe(expected)}, service={Describe(actual)}");
        AssertValueParity((JsonValue)expected, (JsonValue)actual!, path);
    }

    private static void AssertValueParity(JsonValue expected, JsonValue actual, string path)
    {
        // JsonNode exposes no ValueKind; the parsed JsonElement does.
        // xUnit v2 has no user-message Assert.Equal overloads, so every
        // comparison carries the JSON path in an explicit message — a
        // traceparent-shaped value in a problem body is meaningless without
        // knowing WHICH property carries it.
        var expectedElement = expected.GetValue<JsonElement>();
        var actualElement = actual.GetValue<JsonElement>();
        Assert.True(
            expectedElement.ValueKind == actualElement.ValueKind,
            $"kind mismatch at {path}: monolith={expectedElement.ValueKind}, service={actualElement.ValueKind}");
        switch (expectedElement.ValueKind)
        {
            case JsonValueKind.String:
                var expectedString = expectedElement.GetString();
                var actualString = actualElement.GetString();
                Assert.True(
                    string.Equals(expectedString, actualString, StringComparison.Ordinal),
                    $"string mismatch at {path}: monolith={expectedString}, service={actualString}");
                break;
            case JsonValueKind.Number:
                Assert.True(
                    expectedElement.GetDecimal() == actualElement.GetDecimal(),
                    $"number mismatch at {path}: monolith={expectedElement.GetDecimal()}, " +
                    $"service={actualElement.GetDecimal()}");
                break;
            case JsonValueKind.True:
            case JsonValueKind.False:
                Assert.True(
                    expectedElement.GetBoolean() == actualElement.GetBoolean(),
                    $"bool mismatch at {path}: monolith={expectedElement.GetBoolean()}, " +
                    $"service={actualElement.GetBoolean()}");
                break;
        }
    }

    private static string Describe(JsonNode? node) => node switch
    {
        null => "null",
        JsonObject => "object",
        JsonArray => "array",
        JsonValue value => $"value({value.GetValue<JsonElement>().ValueKind})",
        _ => node.GetType().Name,
    };

    /// <summary>Collects every string in a JSON body (decodes \uXXXX escapes).</summary>
    private static IEnumerable<string> CollectStrings(JsonNode? node)
    {
        switch (node)
        {
            case JsonValue value
                when value.GetValue<JsonElement>().ValueKind == JsonValueKind.String:
                yield return value.GetValue<string>();
                break;
            case JsonArray array:
                foreach (var item in array)
                    foreach (var text in CollectStrings(item))
                        yield return text;
                break;
            case JsonObject obj:
                foreach (var property in obj)
                    foreach (var text in CollectStrings(property.Value))
                        yield return text;
                break;
        }
    }

    /// <summary>
    /// Asserts a JSON null (System.Text.Json.Nodes may represent it as a null
    /// reference or as a Null-kind value depending on the parse path).
    /// </summary>
    private static void AssertJsonNull(JsonNode? node)
    {
        if (node is null)
            return;
        Assert.Equal(JsonValueKind.Null, node.GetValue<JsonElement>().ValueKind);
    }

    private static JsonNode FindWarehouse(JsonNode list, string name)
    {
        var match = list.AsArray()
            .FirstOrDefault(w => w?["name"]?.GetValue<string>() == name);
        Assert.NotNull(match);
        return match!;
    }

    /// <summary>The shared 404 problem+json contract: title/status/detail.</summary>
    private static void AssertNotFoundProblem(JsonNode body, int warehouseId)
    {
        Assert.Equal("Resource not found.", body["title"]?.GetValue<string>());
        Assert.Equal(404, body["status"]?.GetValue<int>());
        Assert.Equal($"Склад з Id={warehouseId} не знайдено.", body["detail"]?.GetValue<string>());
    }

    /// <summary>
    /// Asserts the movements page invariant on ONE host: numeric Type values,
    /// newest-first ordering (transfer, write-off, receive), the shared item
    /// resolution and the caller attribution.
    /// </summary>
    private static void AssertMovementOrder(JsonArray items)
    {
        Assert.Equal(3, items.Count);
        var types = items.Select(i => i!["type"]).ToList();
        Assert.All(types, t =>
            Assert.Equal(JsonValueKind.Number, t!.GetValue<JsonElement>().ValueKind));
        Assert.Equal(new[] { 2, 1, 0 }, types.Select(t => t!.GetValue<int>()));

        var quantities = items.Select(i => i!["quantity"]!.GetValue<int>()).ToList();
        Assert.Equal(new[] { 3, 4, 10 }, quantities);

        foreach (var item in items)
        {
            Assert.Equal("Тест Менеджер", item!["createdBy"]?.GetValue<string>());
            AssertJsonNull(item["reference"]);
        }

        // The item name/code resolve on both hosts (asserted via the parity
        // compare against the seeded item in the caller); here we pin that
        // every row carries a non-empty itemName/itemCode.
        Assert.All(items, i =>
        {
            Assert.False(string.IsNullOrWhiteSpace(i!["itemName"]?.GetValue<string>()));
            Assert.False(string.IsNullOrWhiteSpace(i!["itemCode"]?.GetValue<string>()));
        });
    }

    // ------------------------------------------------------------------
    // Helpers — export comparison
    // ------------------------------------------------------------------

    private static void AssertCsvBom(byte[] bytes)
    {
        Assert.NotEmpty(bytes);
        // UTF-8 BOM: without it Excel opens Ukrainian text as mojibake.
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);
    }

    /// <summary>
    /// Splits a CSV into lines and normalizes the columns that differ by
    /// construction: column 0 (Дата — per-host write moments), column 5
    /// (Склад-джерело — the per-host warehouse name) and column 6
    /// (Склад призначення — reduced to empty/present, the name is per-host).
    /// The remaining columns must be byte-identical across hosts.
    /// </summary>
    private static string NormalizeCsv(string text)
    {
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var normalized = new List<string>(lines.Length);
        foreach (var line in lines)
        {
            var fields = line.Split(';');
            Assert.Equal(9, fields.Length);
            fields[0] = "DATA";
            fields[5] = "SRC";
            fields[6] = fields[6].Length == 0 ? string.Empty : "TGT";
            normalized.Add(string.Join(';', fields));
        }
        return string.Join("\r\n", normalized);
    }

    /// <summary>
    /// Opens an exported workbook and returns its rows as string arrays with
    /// the volatile columns normalized the same way as <see cref="NormalizeCsv"/>
    /// (column 0 Дата -> "DATA", column 5 source warehouse -> "SRC", column 6
    /// target warehouse -> "TGT"/empty). Numbers render invariant; the sheet
    /// name is asserted to be the production one.
    /// </summary>
    private static List<string[]> ReadXlsxRows(byte[] bytes)
    {
        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets.Single();
        Assert.Equal("Рухи товарів", sheet.Name);

        var rows = new List<string[]>();
        var dimension = sheet.Dimension
            ?? throw new InvalidOperationException("Exported sheet has no dimension.");
        for (var row = 1; row <= dimension.End.Row; row++)
        {
            var values = new string[dimension.End.Column];
            for (var column = 1; column <= dimension.End.Column; column++)
            {
                var value = sheet.Cells[row, column].Value;
                values[column - 1] = column switch
                {
                    1 => "DATA", // Дата — per-host write moment
                    6 => "SRC",  // Склад-джерело — per-host warehouse name
                    7 => value is null || value as string == string.Empty ? string.Empty : "TGT",
                    _ => NormalizeCell(value),
                };
            }
            rows.Add(values);
        }
        return rows;
    }

    private static string NormalizeCell(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        double number => number.ToString("0", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };
}
