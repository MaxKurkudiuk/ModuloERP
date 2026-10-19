using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ERP.IntegrationTests;

// Stage 18.3: PUT /api/profile/update-info edits username, names and the login
// email. Every test registers its own users (unique emails) to stay isolated.
[Collection("integration")]
public class UpdateProfileTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    private const string Password = "Erp_Test123!";

    [Fact]
    public async Task UpdateInfo_UpdatesUsernameNamesAndEmail()
    {
        var client = _fixture.Client;
        var (token, email) = await RegisterAndLoginAsync(client, "edit");
        var newEmail = $"edited-{Guid.NewGuid():N}@erp.local";

        var response = await PutAsync(client, token, new
        {
            username = "  edited-user  ",
            firstName = "  Ірина  ",
            lastName = "  Шевченко ",
            email = newEmail.ToUpperInvariant(),
            currentPassword = Password,
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("edited-user", profile.GetProperty("username").GetString());
        Assert.Equal("Ірина", profile.GetProperty("firstName").GetString());
        Assert.Equal("Шевченко", profile.GetProperty("lastName").GetString());
        Assert.Equal(newEmail, profile.GetProperty("email").GetString());

        var me = await GetMeAsync(client, token);
        Assert.Equal("edited-user", me.GetProperty("username").GetString());
        Assert.Equal("Ірина", me.GetProperty("firstName").GetString());
        Assert.Equal(newEmail, me.GetProperty("email").GetString());

        Assert.Equal(HttpStatusCode.Unauthorized, await LoginStatusAsync(client, email));
        Assert.Equal(HttpStatusCode.OK, await LoginStatusAsync(client, newEmail));
    }

    [Fact]
    public async Task UpdateInfo_ChangedEmailWithoutPassword_Returns400()
    {
        var client = _fixture.Client;
        var (token, email) = await RegisterAndLoginAsync(client, "nopwd");

        var response = await PutAsync(client, token, new
        {
            username = "nopwd",
            firstName = (string?)null,
            lastName = (string?)null,
            email = $"changed-{Guid.NewGuid():N}@erp.local",
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await ReadErrorsAsync(response);
        Assert.Contains("CurrentPassword", errors.Keys);

        var me = await GetMeAsync(client, token);
        Assert.Equal(email, me.GetProperty("email").GetString());
    }

    [Fact]
    public async Task UpdateInfo_ChangedEmailWrongPassword_Returns400()
    {
        var client = _fixture.Client;
        var (token, email) = await RegisterAndLoginAsync(client, "wrongpwd");
        var newEmail = $"changed-{Guid.NewGuid():N}@erp.local";

        var response = await PutAsync(client, token, new
        {
            username = "wrongpwd",
            firstName = (string?)null,
            lastName = (string?)null,
            email = newEmail,
            currentPassword = "Wrong_Pass1!",
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await ReadErrorsAsync(response);
        Assert.Contains("CurrentPassword", errors.Keys);

        var me = await GetMeAsync(client, token);
        Assert.Equal(email, me.GetProperty("email").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginStatusAsync(client, newEmail));
    }

    [Fact]
    public async Task UpdateInfo_NonEmailChanges_DoNotRequirePassword()
    {
        var client = _fixture.Client;
        var (token, email) = await RegisterAndLoginAsync(client, "nopwdneeded");

        var response = await PutAsync(client, token, new
        {
            username = "renamed-without-password",
            firstName = "Іван",
            lastName = "Петренко",
            email,
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("renamed-without-password", profile.GetProperty("username").GetString());
        Assert.Equal("Іван", profile.GetProperty("firstName").GetString());
    }

    [Fact]
    public async Task UpdateInfo_SameEmailInDifferentCase_IsAllowed()
    {
        var client = _fixture.Client;
        var (token, email) = await RegisterAndLoginAsync(client, "case");

        var response = await PutAsync(client, token, new
        {
            username = "case",
            firstName = (string?)null,
            lastName = (string?)null,
            email = email.ToUpperInvariant(),
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await GetMeAsync(client, token);
        Assert.Equal(email, me.GetProperty("email").GetString());
        Assert.Equal(HttpStatusCode.OK, await LoginStatusAsync(client, email));
    }

    [Fact]
    public async Task UpdateInfo_EmailTakenByAnotherUser_Returns400()
    {
        var client = _fixture.Client;
        var (_, ownerEmail) = await RegisterAndLoginAsync(client, "owner");
        var (intruderToken, intruderEmail) = await RegisterAndLoginAsync(client, "intruder");

        var response = await PutAsync(client, intruderToken, new
        {
            username = "intruder",
            firstName = (string?)null,
            lastName = (string?)null,
            email = ownerEmail,
            currentPassword = Password,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await ReadErrorsAsync(response);
        Assert.Contains("Email", errors.Keys);

        var me = await GetMeAsync(client, intruderToken);
        Assert.Equal(intruderEmail, me.GetProperty("email").GetString());
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("")]
    public async Task UpdateInfo_InvalidEmail_Returns400(string email)
    {
        var client = _fixture.Client;
        var (token, _) = await RegisterAndLoginAsync(client, "badmail");

        var response = await PutAsync(client, token, new
        {
            username = "badmail",
            firstName = (string?)null,
            lastName = (string?)null,
            email,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await ReadErrorsAsync(response);
        Assert.Contains("Email", errors.Keys);
    }

    [Fact]
    public async Task UpdateInfo_TooLongFirstName_Returns400()
    {
        var client = _fixture.Client;
        var (token, email) = await RegisterAndLoginAsync(client, "longname");

        var response = await PutAsync(client, token, new
        {
            username = "longname",
            firstName = new string('a', 101),
            lastName = (string?)null,
            email,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await ReadErrorsAsync(response);
        Assert.Contains("FirstName", errors.Keys);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public async Task UpdateInfo_InvalidUsername_Returns400(string username)
    {
        var client = _fixture.Client;
        var (token, email) = await RegisterAndLoginAsync(client, "badname");

        var response = await PutAsync(client, token, new
        {
            username,
            firstName = (string?)null,
            lastName = (string?)null,
            email,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await ReadErrorsAsync(response);
        Assert.Contains("Username", errors.Keys);
    }

    [Fact]
    public async Task UpdateInfo_BlankNames_AreStoredAsNull()
    {
        var client = _fixture.Client;
        var (token, email) = await RegisterAndLoginAsync(client, "blank");

        var response = await PutAsync(client, token, new
        {
            username = "blank",
            firstName = "   ",
            lastName = "",
            email,
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("firstName").ValueKind);
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("lastName").ValueKind);
    }

    [Fact]
    public async Task UpdateInfo_RejectsAnonymousRequests()
    {
        var client = _fixture.Factory.CreateClient();

        var response = await client.PutAsJsonAsync("/api/profile/update-info", new
        {
            username = "anon",
            firstName = "Анонім",
            lastName = "Анонімов",
            email = $"anon-{Guid.NewGuid():N}@erp.local",
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> PutAsync(
        HttpClient client, string token, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "/api/profile/update-info")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }

    private static async Task<JsonElement> GetMeAsync(HttpClient client, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/profile/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<HttpStatusCode> LoginStatusAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync(
            "/api/auth/login", new { email, password = Password });
        return response.StatusCode;
    }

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

    private async Task<(string Token, string Email)> RegisterAndLoginAsync(
        HttpClient client, string prefix)
    {
        var email = $"{prefix}-{Guid.NewGuid():N}@erp.local";

        var register = await client.PostAsJsonAsync("/api/auth/register", new
        {
            username = prefix,
            firstName = "Тест",
            lastName = "Профіль",
            email,
            password = Password,
            role = 1,
        });
        register.EnsureSuccessStatusCode();
        await _fixture.ActivateUserAsync(email);

        var login = await client.PostAsJsonAsync(
            "/api/auth/login", new { email, password = Password });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;
        return (token, email);
    }
}
