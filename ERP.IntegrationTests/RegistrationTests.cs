using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ERP.IntegrationTests;

// Stage 18.5: public registration requires first/last name and creates a
// pending account. Login stays blocked until an administrator activates it.
[Collection("integration")]
public class RegistrationTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    private const string Password = "Erp_Test123!";

    [Fact]
    public async Task Register_WithoutNames_Returns400()
    {
        var response = await _fixture.Client.PostAsJsonAsync("/api/auth/register", new
        {
            username = "no-names",
            email = UniqueEmail("no-names"),
            password = Password,
            role = 2,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await ReadErrorsAsync(response);
        Assert.Contains("FirstName", errors.Keys);
        Assert.Contains("LastName", errors.Keys);
    }

    [Fact]
    public async Task Register_WithBlankNames_Returns400()
    {
        var response = await _fixture.Client.PostAsJsonAsync("/api/auth/register", new
        {
            username = "blank-names",
            firstName = "   ",
            lastName = string.Empty,
            email = UniqueEmail("blank-names"),
            password = Password,
            role = 2,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await ReadErrorsAsync(response);
        Assert.Contains("FirstName", errors.Keys);
        Assert.Contains("LastName", errors.Keys);
    }

    [Fact]
    public async Task Register_CreatesPendingAccountWithoutToken()
    {
        var email = UniqueEmail("pending");

        var response = await _fixture.Client.PostAsJsonAsync("/api/auth/register", new
        {
            username = "pending-user",
            firstName = "Іван",
            lastName = "Петренко",
            email,
            password = Password,
            role = 2,
        });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("pending-user", body.GetProperty("username").GetString());
        Assert.Equal("WarehouseWorker", body.GetProperty("role").GetString());
        Assert.Equal("PendingApproval", body.GetProperty("status").GetString());
        Assert.False(body.TryGetProperty("token", out _));

        var login = await _fixture.Client.PostAsJsonAsync(
            "/api/auth/login", new { email, password = Password });
        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
    }

    [Fact]
    public async Task Register_AfterAdminApproval_AllowsLoginWithTrimmedNames()
    {
        var email = UniqueEmail("approved");

        var register = await _fixture.Client.PostAsJsonAsync("/api/auth/register", new
        {
            username = "approved-user",
            firstName = "  Іван  ",
            lastName = "  Петренко  ",
            email,
            password = Password,
            role = 1,
        });
        register.EnsureSuccessStatusCode();

        await _fixture.ActivateUserAsync(email);

        var login = await _fixture.Client.PostAsJsonAsync(
            "/api/auth/login", new { email, password = Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/profile/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var profileResponse = await _fixture.Client.SendAsync(request);
        profileResponse.EnsureSuccessStatusCode();
        var profile = await profileResponse.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("Іван", profile.GetProperty("firstName").GetString());
        Assert.Equal("Петренко", profile.GetProperty("lastName").GetString());
    }

    private static string UniqueEmail(string prefix)
        => $"{prefix}-{Guid.NewGuid():N}@erp.local";

    private static async Task<Dictionary<string, string[]>> ReadErrorsAsync(
        HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("errors")
            .EnumerateObject()
            .ToDictionary(
                p => p.Name,
                p => p.Value.EnumerateArray().Select(v => v.GetString() ?? "").ToArray());
    }
}
