using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Enums;
using Microsoft.EntityFrameworkCore;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 25, Step 3: <c>/api/users</c> Admin API. Covers listing/filtering,
/// activation, block/unblock, role changes, self-protection and the
/// 401/403/404/400 contract. The integration container is shared, so every
/// account is registered with a unique tag and deleted in a <c>finally</c>.
/// </summary>
[Collection("integration")]
public class UserAdminTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    private const string Password = ReadModelTestSupport.TestPassword;

    [Fact]
    public async Task Endpoints_RequireAdminRole()
    {
        using var anonymous = _fixture.Factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.PatchAsJsonAsync("/api/users/1/block", new { })).StatusCode);

        var client = _fixture.Client;

        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PatchAsJsonAsync("/api/users/1/role", new { role = 1 })).StatusCode);

        await ReadModelTestSupport.LoginAsWorkerAsync(_fixture, client);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PatchAsJsonAsync("/api/users/1/status", new { status = 2 })).StatusCode);
    }

    [Fact]
    public async Task GetUsers_FiltersAndPagesRegisteredAccounts()
    {
        var tag = ReadModelTestSupport.NewTag();
        var pendingEmail = await RegisterUserAsync($"user-list-{tag}-a", role: 2);
        var blockedEmail = await RegisterUserAsync($"user-list-{tag}-b", role: 2);
        var managerEmail = await RegisterUserAsync($"user-list-{tag}-c", role: 1);
        await _fixture.SetUserStatusAsync(blockedEmail, UserStatus.Blocked);

        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        try
        {
            var all = await client.GetFromJsonAsync<JsonElement>(
                $"/api/users?search={tag}&pageSize=100");

            Assert.Equal(3, all.GetProperty("totalCount").GetInt32());
            var items = all.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(3, items.Count);

            var pending = items.Single(i =>
                i.GetProperty("email").GetString() == pendingEmail);
            Assert.Equal("Тест Користувач", pending.GetProperty("displayName").GetString());
            Assert.Equal((int)UserStatus.PendingApproval, pending.GetProperty("status").GetInt32());
            Assert.Equal((int)UserRole.WarehouseWorker, pending.GetProperty("role").GetInt32());
            Assert.NotEqual(JsonValueKind.Null, pending.GetProperty("createdAt").ValueKind);
            Assert.True(pending.TryGetProperty("id", out _));

            var pendingOnly = await client.GetFromJsonAsync<JsonElement>(
                $"/api/users?search={tag}&status={(int)UserStatus.PendingApproval}");
            Assert.Equal(2, pendingOnly.GetProperty("totalCount").GetInt32());

            var blockedOnly = await client.GetFromJsonAsync<JsonElement>(
                $"/api/users?search={tag}&status={(int)UserStatus.Blocked}");
            Assert.Equal(1, blockedOnly.GetProperty("totalCount").GetInt32());

            var managers = await client.GetFromJsonAsync<JsonElement>(
                $"/api/users?search={tag}&role={(int)UserRole.Manager}");
            Assert.Equal(1, managers.GetProperty("totalCount").GetInt32());
            var managerItems = managers.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(managerEmail, managerItems[0].GetProperty("email").GetString());

            var firstPage = await client.GetFromJsonAsync<JsonElement>(
                $"/api/users?search={tag}&page=1&pageSize=2");
            Assert.Equal(3, firstPage.GetProperty("totalCount").GetInt32());
            Assert.Equal(2, firstPage.GetProperty("pageSize").GetInt32());
            Assert.Equal(2, firstPage.GetProperty("items").GetArrayLength());

            var secondPage = await client.GetFromJsonAsync<JsonElement>(
                $"/api/users?search={tag}&page=2&pageSize=2");
            Assert.Equal(3, secondPage.GetProperty("totalCount").GetInt32());
            Assert.Equal(1, secondPage.GetProperty("items").GetArrayLength());
        }
        finally
        {
            await DeleteUsersAsync(pendingEmail, blockedEmail, managerEmail);
        }
    }

    [Fact]
    public async Task GetUser_ReturnsDetailsAnd404ForUnknownId()
    {
        var tag = ReadModelTestSupport.NewTag();
        var email = await RegisterUserAsync($"user-details-{tag}", role: 2);

        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        try
        {
            var id = await GetUserIdAsync(email);

            var details = await client.GetFromJsonAsync<JsonElement>($"/api/users/{id}");
            Assert.Equal(email, details.GetProperty("email").GetString());
            Assert.Equal("Тест", details.GetProperty("firstName").GetString());
            Assert.Equal("Користувач", details.GetProperty("lastName").GetString());
            Assert.Equal((int)UserStatus.PendingApproval, details.GetProperty("status").GetInt32());

            var missing = await client.GetAsync($"/api/users/{int.MaxValue}");
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }
        finally
        {
            await DeleteUsersAsync(email);
        }
    }

    [Fact]
    public async Task Activate_PendingAccount_AllowsLogin()
    {
        var tag = ReadModelTestSupport.NewTag();
        var email = await RegisterUserAsync($"user-activate-{tag}", role: 2);

        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        try
        {
            var id = await GetUserIdAsync(email);

            var response = await client.PatchAsJsonAsync($"/api/users/{id}/activate", new { });
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal((int)UserStatus.Active, body.GetProperty("status").GetInt32());

            var login = await client.PostAsJsonAsync(
                "/api/auth/login", new { email, password = Password });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);

            // A second activation is an invalid transition and reports why.
            var again = await client.PatchAsJsonAsync($"/api/users/{id}/activate", new { });
            Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
            Assert.Contains("вже активний", await again.Content.ReadAsStringAsync());
        }
        finally
        {
            await DeleteUsersAsync(email);
        }
    }

    [Fact]
    public async Task Block_ThenUnblock_TogglesLogin()
    {
        var tag = ReadModelTestSupport.NewTag();
        var email = await RegisterUserAsync($"user-block-{tag}", role: 2);
        await _fixture.ActivateUserAsync(email);

        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        try
        {
            var id = await GetUserIdAsync(email);

            var blocked = await client.PatchAsJsonAsync($"/api/users/{id}/block", new { });
            blocked.EnsureSuccessStatusCode();
            var blockedBody = await blocked.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal((int)UserStatus.Blocked, blockedBody.GetProperty("status").GetInt32());

            var loginBlocked = await client.PostAsJsonAsync(
                "/api/auth/login", new { email, password = Password });
            Assert.Equal(HttpStatusCode.Forbidden, loginBlocked.StatusCode);
            Assert.Contains("заблокований", await loginBlocked.Content.ReadAsStringAsync());

            var unblocked = await client.PatchAsJsonAsync($"/api/users/{id}/unblock", new { });
            unblocked.EnsureSuccessStatusCode();
            var unblockedBody = await unblocked.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal((int)UserStatus.Active, unblockedBody.GetProperty("status").GetInt32());

            var login = await client.PostAsJsonAsync(
                "/api/auth/login", new { email, password = Password });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }
        finally
        {
            await DeleteUsersAsync(email);
        }
    }

    [Fact]
    public async Task UpdateStatus_ActivatesBlocksAndUnblocks()
    {
        var tag = ReadModelTestSupport.NewTag();
        var email = await RegisterUserAsync($"user-status-{tag}", role: 2);

        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        try
        {
            var id = await GetUserIdAsync(email);

            var activated = await client.PatchAsJsonAsync(
                $"/api/users/{id}/status", new { status = (int)UserStatus.Active });
            activated.EnsureSuccessStatusCode();
            Assert.Equal((int)UserStatus.Active,
                (await activated.Content.ReadFromJsonAsync<JsonElement>())
                    .GetProperty("status").GetInt32());

            var blocked = await client.PatchAsJsonAsync(
                $"/api/users/{id}/status", new { status = (int)UserStatus.Blocked });
            blocked.EnsureSuccessStatusCode();
            Assert.Equal((int)UserStatus.Blocked,
                (await blocked.Content.ReadFromJsonAsync<JsonElement>())
                    .GetProperty("status").GetInt32());

            // Active on a blocked account is an unblock, not an activation error.
            var unblocked = await client.PatchAsJsonAsync(
                $"/api/users/{id}/status", new { status = (int)UserStatus.Active });
            unblocked.EnsureSuccessStatusCode();
            Assert.Equal((int)UserStatus.Active,
                (await unblocked.Content.ReadFromJsonAsync<JsonElement>())
                    .GetProperty("status").GetInt32());
        }
        finally
        {
            await DeleteUsersAsync(email);
        }
    }

    [Fact]
    public async Task UpdateRole_ChangesRole()
    {
        var tag = ReadModelTestSupport.NewTag();
        var email = await RegisterUserAsync($"user-role-{tag}", role: 2);
        await _fixture.ActivateUserAsync(email);

        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        try
        {
            var id = await GetUserIdAsync(email);

            var response = await client.PatchAsJsonAsync(
                $"/api/users/{id}/role", new { role = (int)UserRole.Manager });
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal((int)UserRole.Manager, body.GetProperty("role").GetInt32());

            var details = await client.GetFromJsonAsync<JsonElement>($"/api/users/{id}");
            Assert.Equal((int)UserRole.Manager, details.GetProperty("role").GetInt32());
        }
        finally
        {
            await DeleteUsersAsync(email);
        }
    }

    [Fact]
    public async Task Admin_CannotBlockOrDemoteSelf()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var me = await client.GetFromJsonAsync<JsonElement>("/api/profile/me");
        var selfId = await GetUserIdAsync(me.GetProperty("email").GetString()!);

        var block = await client.PatchAsJsonAsync($"/api/users/{selfId}/block", new { });
        Assert.Equal(HttpStatusCode.BadRequest, block.StatusCode);
        Assert.Contains("власний", await block.Content.ReadAsStringAsync());

        var status = await client.PatchAsJsonAsync(
            $"/api/users/{selfId}/status", new { status = (int)UserStatus.Blocked });
        Assert.Equal(HttpStatusCode.BadRequest, status.StatusCode);

        var role = await client.PatchAsJsonAsync(
            $"/api/users/{selfId}/role", new { role = (int)UserRole.Manager });
        Assert.Equal(HttpStatusCode.BadRequest, role.StatusCode);
        Assert.Contains("власну роль", await role.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Mutations_UnknownId_Return404()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var id = int.MaxValue;

        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PatchAsJsonAsync($"/api/users/{id}/activate", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PatchAsJsonAsync($"/api/users/{id}/block", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PatchAsJsonAsync($"/api/users/{id}/unblock", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PatchAsJsonAsync(
                $"/api/users/{id}/status", new { status = (int)UserStatus.Active })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PatchAsJsonAsync(
                $"/api/users/{id}/role", new { role = (int)UserRole.Manager })).StatusCode);
    }

    [Fact]
    public async Task InvalidBodies_Return400WithUkrainianMessages()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        // Validation runs before the account lookup, so an unknown id still
        // produces 400 (not 404) for a malformed body.
        var id = int.MaxValue;

        var badStatus = await client.PatchAsJsonAsync(
            $"/api/users/{id}/status", new { status = (int)UserStatus.PendingApproval });
        Assert.Equal(HttpStatusCode.BadRequest, badStatus.StatusCode);
        Assert.Contains("Дозволені статуси", await badStatus.Content.ReadAsStringAsync());

        var missingStatus = await client.PatchAsJsonAsync($"/api/users/{id}/status", new { });
        Assert.Equal(HttpStatusCode.BadRequest, missingStatus.StatusCode);

        var badRole = await client.PatchAsJsonAsync($"/api/users/{id}/role", new { role = 99 });
        Assert.Equal(HttpStatusCode.BadRequest, badRole.StatusCode);
        Assert.Contains("Невідома роль", await badRole.Content.ReadAsStringAsync());

        var missingRole = await client.PatchAsJsonAsync($"/api/users/{id}/role", new { });
        Assert.Equal(HttpStatusCode.BadRequest, missingRole.StatusCode);
    }

    private async Task<string> RegisterUserAsync(string emailPrefix, int role)
    {
        var email = $"{emailPrefix}-{Guid.NewGuid():N}@erp.local";
        var response = await _fixture.Client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Тест",
            lastName = "Користувач",
            email,
            password = Password,
            role,
        });
        response.EnsureSuccessStatusCode();
        return email;
    }

    private Task<int> GetUserIdAsync(string email)
        => ReadModelTestSupport.WithCoreAsync(_fixture, db => db.Users
            .AsNoTracking()
            .Where(u => u.Email == email)
            .Select(u => u.Id)
            .SingleAsync());

    private Task<int> DeleteUsersAsync(params string[] emails)
        => ReadModelTestSupport.WithCoreAsync(_fixture, db => db.Users
            .Where(u => emails.Contains(u.Email))
            .ExecuteDeleteAsync());
}
