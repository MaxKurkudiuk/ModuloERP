using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ERP.IntegrationTests;

// Stage 17.1: GET /api/profile/me reads the user id from the JWT and returns
// the profile of that exact user. Rows are isolated by unique email.
[Collection("integration")]
public class ProfileTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task GetMe_ReturnsProfileOfAuthenticatedUser()
    {
        var client = _fixture.Client;
        var email = $"profile-{Guid.NewGuid():N}@erp.local";
        const string password = "Erp_Test123!";

        var register = await client.PostAsJsonAsync("/api/auth/register", new
        {
            username = "profile-manager",
            firstName = "  Олена  ",
            lastName = "Коваль",
            email,
            password,
            role = 1, // Manager
        });
        register.EnsureSuccessStatusCode();
        await _fixture.ActivateUserAsync(email);

        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        var response = await client.GetAsync("/api/profile/me");
        response.EnsureSuccessStatusCode();
        var profile = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(email, profile.GetProperty("email").GetString());
        Assert.Equal("profile-manager", profile.GetProperty("username").GetString());
        Assert.Equal("Олена", profile.GetProperty("firstName").GetString());
        Assert.Equal("Коваль", profile.GetProperty("lastName").GetString());
        Assert.Equal(1, profile.GetProperty("role").GetInt32());
        Assert.True(profile.GetProperty("createdAt").GetDateTime() <= DateTime.UtcNow);
    }

    [Fact]
    public async Task GetMe_ReturnsEachUsersOwnProfile()
    {
        var client = _fixture.Client;
        var (tokenA, emailA) = await RegisterAndLoginAsync(client, "first");
        var (tokenB, emailB) = await RegisterAndLoginAsync(client, "second");

        async Task<string> EmailForAsync(string token)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/profile/me");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var response = await client.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("email").GetString()!;
        }

        Assert.Equal(emailA, await EmailForAsync(tokenA));
        Assert.Equal(emailB, await EmailForAsync(tokenB));
    }

    [Fact]
    public async Task GetMe_RejectsAnonymousRequests()
    {
        var client = _fixture.Factory.CreateClient();

        var response = await client.GetAsync("/api/profile/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task<(string Token, string Email)> RegisterAndLoginAsync(
        HttpClient client, string prefix)
    {
        var email = $"{prefix}-{Guid.NewGuid():N}@erp.local";
        const string password = "Erp_Test123!";

        var register = await client.PostAsJsonAsync("/api/auth/register", new
        {
            username = prefix,
            firstName = "Тест",
            lastName = "Користувач",
            email,
            password,
            role = 1,
        });
        register.EnsureSuccessStatusCode();
        await _fixture.ActivateUserAsync(email);

        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;
        return (token, email);
    }
}
