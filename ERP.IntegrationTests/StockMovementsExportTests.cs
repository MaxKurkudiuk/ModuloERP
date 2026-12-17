using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace ERP.IntegrationTests;

// Stage 27, Step 2: GET /api/stocks/movements/export — .xlsx/.csv download with
// the journal's filters, 400 on an unknown format, 401 anonymous. Delta-based
// (shared container), unique warehouses/items per test.
[Collection("integration")]
public class StockMovementsExportTests(TestFixture fixture)
{
    private const string XlsxContentType =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task ExportMovements_Xlsx_ReturnsWorkbookFile()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var (itemId, _) = await CreateItemAsync(client);
        var warehouseId = await CreateWarehouseAsync(client);

        var adjust = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity = 7 });
        adjust.EnsureSuccessStatusCode();

        var response = await client.GetAsync(
            $"/api/stocks/movements/export?format=xlsx&warehouseId={warehouseId}");
        response.EnsureSuccessStatusCode();

        Assert.Equal(XlsxContentType, response.Content.Headers.ContentType?.MediaType);

        // The format value is parsed case-insensitively (same file, same headers).
        var upper = await client.GetAsync(
            $"/api/stocks/movements/export?format=XLSX&warehouseId={warehouseId}");
        upper.EnsureSuccessStatusCode();
        Assert.Equal(XlsxContentType, upper.Content.Headers.ContentType?.MediaType);

        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.NotEmpty(bytes);
        // An .xlsx file is a ZIP container: it starts with the "PK" magic.
        Assert.Equal((byte)'P', bytes[0]);
        Assert.Equal((byte)'K', bytes[1]);

        var disposition = response.Content.Headers.ContentDisposition?.ToString() ?? string.Empty;
        Assert.Contains("stock-movements.xlsx", disposition);
    }

    [Fact]
    public async Task ExportMovements_Csv_MatchesJournalRows()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var (itemId, itemCode) = await CreateItemAsync(client);
        var warehouseId = await CreateWarehouseAsync(client);

        var receive = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity = 7 });
        receive.EnsureSuccessStatusCode();
        var writeOff = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity = -3 });
        writeOff.EnsureSuccessStatusCode();

        // The journal and the export share the same filter: same row count.
        // page/pageSize are deliberately nonsense: an export ignores paging.
        var journal = await client.GetFromJsonAsync<JsonElement>(
            $"/api/stocks/movements?warehouseId={warehouseId}");
        var expectedRows = journal.GetProperty("totalCount").GetInt32();
        Assert.Equal(2, expectedRows);

        var response = await client.GetAsync(
            $"/api/stocks/movements/export?format=csv&warehouseId={warehouseId}&page=99&pageSize=1");
        response.EnsureSuccessStatusCode();
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);

        var text = await ReadCsvAsync(response);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        // Header + one line per journal row (no paging: every match is exported).
        Assert.Equal(expectedRows + 1, lines.Length);
        Assert.Contains("Дата;Тип;Код товару;Товар;Кількість;Склад-джерело;Склад призначення;Хто створив;Посилання", lines[0]);
        Assert.Contains(itemCode, text);
        Assert.Contains("Тест Менеджер", text);

        // Newest first, same as the journal: the write-off precedes the receive.
        Assert.Contains("Списання", lines[1]);
        Assert.Contains("Оприбуткування", lines[2]);

        var disposition = response.Content.Headers.ContentDisposition?.ToString() ?? string.Empty;
        Assert.Contains("stock-movements.csv", disposition);
    }

    [Fact]
    public async Task ExportMovements_TypeAndDateFilters_AppliedLikeJournal()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var (itemId, _) = await CreateItemAsync(client);
        var fromId = await CreateWarehouseAsync(client);
        var toId = await CreateWarehouseAsync(client);

        var receive = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId = fromId, itemId, quantity = 10 });
        receive.EnsureSuccessStatusCode();
        var transfer = await client.PostAsJsonAsync("/api/stocks/transfer", new
        {
            fromWarehouseId = fromId,
            toWarehouseId = toId,
            itemId,
            quantity = 3,
        });
        transfer.EnsureSuccessStatusCode();

        // Warehouse + type filter: only the transfer row, same as the journal.
        var journal = await client.GetFromJsonAsync<JsonElement>(
            $"/api/stocks/movements?warehouseId={toId}&type=2");
        var expectedRows = journal.GetProperty("totalCount").GetInt32();
        Assert.Equal(1, expectedRows);

        var filtered = await client.GetAsync(
            $"/api/stocks/movements/export?format=csv&warehouseId={toId}&type=2");
        filtered.EnsureSuccessStatusCode();
        var filteredText = await ReadCsvAsync(filtered);
        var filteredLines = filteredText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(expectedRows + 1, filteredLines.Length);
        Assert.Contains("Переміщення", filteredText);

        // Date filter in the far future: header only, no data rows.
        var empty = await client.GetAsync(
            "/api/stocks/movements/export?format=csv&fromDate=2999-01-01T00:00:00Z");
        empty.EnsureSuccessStatusCode();
        var emptyText = await ReadCsvAsync(empty);
        var emptyLines = emptyText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Single(emptyLines);
    }

    [Fact]
    public async Task ExportMovements_UnknownFormat_Returns400()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var bad = await client.GetAsync("/api/stocks/movements/export?format=pdf");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var missing = await client.GetAsync("/api/stocks/movements/export");
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    [Fact]
    public async Task ExportMovements_Anonymous_Returns401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        var response = await client.GetAsync("/api/stocks/movements/export?format=csv");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ExportMovements_WarehouseWorker_Allowed()
    {
        // Movements are readable by the worker role, so the export is too.
        var client = _fixture.Client;
        var token = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.GetAsync("/api/stocks/movements/export?format=csv");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
    }

    // Reads the whole response as CSV text. The UTF-8 BOM the service emits
    // surfaces as a leading \uFEFF, which the header assertion tolerates.
    private static async Task<string> ReadCsvAsync(HttpResponseMessage response)
    {
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.NotEmpty(bytes);
        // UTF-8 BOM: without it Excel opens Ukrainian text as mojibake.
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);
        return Encoding.UTF8.GetString(bytes);
    }

    private static async Task<(int Id, string Code)> CreateItemAsync(HttpClient client)
    {
        var code = $"SKU-EXP-{Guid.NewGuid():N}";
        var response = await client.PostAsJsonAsync(
            "/api/items", new { code, name = "Export test item", basePrice = 10m });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("id").GetInt32(), code);
    }

    private static async Task<int> CreateWarehouseAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"WH exp {Guid.NewGuid():N}", location = "Test" });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }
}
