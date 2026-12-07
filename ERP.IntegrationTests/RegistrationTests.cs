using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Enums;

namespace ERP.IntegrationTests;

// Stage 18.5/18.6: public registration requires first/last name (no username)
// and creates a pending account. Login stays blocked until an administrator
// activates it.
[Collection("integration")]
public class RegistrationTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    private const string Password = ReadModelTestSupport.TestPassword;

    [Fact]
    public async Task Register_WithoutNames_Returns400()
    {
        var response = await _fixture.Client.PostAsJsonAsync("/api/auth/register", new
        {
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
    public async Task Register_CreatesPendingAccountWithoutTokenOrUsername()
    {
        var email = UniqueEmail("pending");

        var response = await _fixture.Client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Іван",
            lastName = "Петренко",
            email,
            password = Password,
            role = 2,
        });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Іван", body.GetProperty("firstName").GetString());
        Assert.Equal("Петренко", body.GetProperty("lastName").GetString());
        Assert.Equal(email, body.GetProperty("email").GetString());
        Assert.Equal("WarehouseWorker", body.GetProperty("role").GetString());
        Assert.Equal("PendingApproval", body.GetProperty("status").GetString());
        Assert.False(body.TryGetProperty("token", out _));
        Assert.False(body.TryGetProperty("username", out _));

        var login = await _fixture.Client.PostAsJsonAsync(
            "/api/auth/login", new { email, password = Password });
        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
    }

    [Fact]
    public async Task Login_BlockedAccount_Returns403WithUkrainianMessage()
    {
        var email = UniqueEmail("blocked");

        var register = await _fixture.Client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Іван",
            lastName = "Петренко",
            email,
            password = Password,
            role = 2,
        });
        register.EnsureSuccessStatusCode();

        await _fixture.SetUserStatusAsync(email, UserStatus.Blocked);

        var login = await _fixture.Client.PostAsJsonAsync(
            "/api/auth/login", new { email, password = Password });

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Contains("заблокований", await login.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Register_AfterAdminApproval_AllowsLoginWithTrimmedNames()
    {
        var email = UniqueEmail("approved");

        var register = await _fixture.Client.PostAsJsonAsync("/api/auth/register", new
        {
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
        var loginBody = await login.Content.ReadFromJsonAsync<JsonElement>();
        var token = loginBody.GetProperty("token").GetString()!;
        Assert.Equal("Іван", loginBody.GetProperty("firstName").GetString());
        Assert.Equal("Петренко", loginBody.GetProperty("lastName").GetString());
        Assert.Equal(email, loginBody.GetProperty("email").GetString());
        Assert.False(loginBody.TryGetProperty("username", out _));

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/profile/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var profileResponse = await _fixture.Client.SendAsync(request);
        profileResponse.EnsureSuccessStatusCode();
        var profile = await profileResponse.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("Іван", profile.GetProperty("firstName").GetString());
        Assert.Equal("Петренко", profile.GetProperty("lastName").GetString());
        Assert.Equal(email, profile.GetProperty("email").GetString());
        Assert.False(profile.TryGetProperty("username", out _));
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
