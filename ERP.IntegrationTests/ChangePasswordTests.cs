using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ERP.IntegrationTests;

// Stage 17.2: self-service password change. Each test registers its own user
// (unique email) so the shared container stays isolated.
[Collection("integration")]
public class ChangePasswordTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    private const string OldPassword = "Erp_Old123!";
    private const string NewPassword = "Erp_New456!";

    [Fact]
    public async Task ChangePassword_ValidRequest_ReplacesPassword()
    {
        var client = _fixture.Client;
        var (token, email) = await RegisterAndLoginAsync(client);

        var response = await PostChangeAsync(client, token, OldPassword, NewPassword, NewPassword);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, await LoginStatusAsync(client, email, OldPassword));
        Assert.Equal(HttpStatusCode.OK, await LoginStatusAsync(client, email, NewPassword));
    }

    [Fact]
    public async Task ChangePassword_WrongCurrentPassword_Returns400AndKeepsPassword()
    {
        var client = _fixture.Client;
        var (token, email) = await RegisterAndLoginAsync(client);

        var response = await PostChangeAsync(client, token, "Wrong_Pass1!", NewPassword, NewPassword);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await ReadErrorsAsync(response);
        Assert.Contains("CurrentPassword", errors.Keys);
        Assert.Equal(HttpStatusCode.OK, await LoginStatusAsync(client, email, OldPassword));
    }

    [Theory]
    [InlineData("Abc1!")]      // shorter than 8
    [InlineData("abcdefgh!")]  // no digit
    [InlineData("abcdefgh1")]  // no special character
    public async Task ChangePassword_WeakNewPassword_Returns400(string newPassword)
    {
        var client = _fixture.Client;
        var (token, email) = await RegisterAndLoginAsync(client);

        var response = await PostChangeAsync(client, token, OldPassword, newPassword, newPassword);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await ReadErrorsAsync(response);
        Assert.Contains("NewPassword", errors.Keys);
        Assert.Equal(HttpStatusCode.OK, await LoginStatusAsync(client, email, OldPassword));
    }

    [Fact]
    public async Task ChangePassword_MismatchedConfirmation_Returns400()
    {
        var client = _fixture.Client;
        var (token, email) = await RegisterAndLoginAsync(client);

        var response = await PostChangeAsync(client, token, OldPassword, NewPassword, "Erp_New456?");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await ReadErrorsAsync(response);
        Assert.Contains("ConfirmNewPassword", errors.Keys);
        Assert.Equal(HttpStatusCode.OK, await LoginStatusAsync(client, email, OldPassword));
    }

    [Fact]
    public async Task ChangePassword_RejectsAnonymousRequests()
    {
        var client = _fixture.Factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/profile/change-password", new
        {
            currentPassword = OldPassword,
            newPassword = NewPassword,
            confirmNewPassword = NewPassword,
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> PostChangeAsync(
        HttpClient client, string token, string current, string next, string confirm)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/profile/change-password")
        {
            Content = JsonContent.Create(new
            {
                currentPassword = current,
                newPassword = next,
                confirmNewPassword = confirm,
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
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

    private static async Task<HttpStatusCode> LoginStatusAsync(
        HttpClient client, string email, string password)
    {
        var response = await client.PostAsJsonAsync(
            "/api/auth/login", new { email, password });
        return response.StatusCode;
    }

    private async Task<(string Token, string Email)> RegisterAndLoginAsync(HttpClient client)
    {
        var email = $"pwd-{Guid.NewGuid():N}@erp.local";

        var register = await client.PostAsJsonAsync("/api/auth/register", new
        {
            username = "pwd-user",
            firstName = "Тест",
            lastName = "Пароль",
            email,
            password = OldPassword,
            role = 1,
        });
        register.EnsureSuccessStatusCode();
        await _fixture.ActivateUserAsync(email);

        var login = await client.PostAsJsonAsync(
            "/api/auth/login", new { email, password = OldPassword });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;
        return (token, email);
    }
}
