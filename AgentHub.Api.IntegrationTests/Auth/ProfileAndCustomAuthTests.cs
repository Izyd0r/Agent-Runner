using System.Net;
using System.Net.Http.Json;
using Shouldly;

namespace AgentHub.Api.IntegrationTests.Auth;

/// <summary>
/// Testy integracyjne własnych endpointów konta i profilu (/api/auth/signup, /api/me, /api/me/email, /api/me/password, /api/auth/forgot-password).
/// Cel: weryfikacja normalizacji pól profilu (DisplayName, @GitHubUsername, RoleTitle), zmiany adresu e-mail i hasła,
/// obsługi konfliktów duplikacji (409), resetu hasła także dla niepotwierdzonych kont oraz autoryzacji 401.
/// </summary>
public class ProfileAndCustomAuthTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private record MeDto(
        string Id,
        string Email,
        string DisplayName,
        string? GitHubUsername,
        string? RoleTitle);

    // ---------- Rejestracja z profilem (/api/auth/signup) ----------

    // Co testuje: tworzenie konta z przycinaniem białych znaków i usuwaniem prefiksu '@' z GitHubUsername.
    // Po co: zapewnia spójne dane profilu w bazie i waliduje wymagane pola (400 przy brakach lub duplikacie e-maila).
    [Fact]
    public async Task Signup_with_valid_data_creates_user_and_normalizes_profile_fields()
    {
        var client = factory.CreateClient();
        var email = AuthHelper.NewEmail();

        var res = await client.PostAsJsonAsync("/api/auth/signup", new
        {
            email = $"  {email}  ",
            password = AuthHelper.DefaultPassword,
            displayName = "  Jane Doe  ",
            gitHubUsername = "  @janedoe  ",
            roleTitle = "  Staff Engineer  "
        });

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var created = (await res.Content.ReadFromJsonAsync<MeDto>())!;
        created.Email.ShouldBe(email);
        created.DisplayName.ShouldBe("Jane Doe");

        // Verify login works and /api/me returns normalized optional fields
        var tokens = await client.LoginForTokensAsync(email);
        client.UseBearer(tokens.AccessToken);

        var me = await GetMe(client);
        me.Id.ShouldBe(created.Id);
        me.DisplayName.ShouldBe("Jane Doe");
        me.GitHubUsername.ShouldBe("janedoe");
        me.RoleTitle.ShouldBe("Staff Engineer");
    }

    [Fact]
    public async Task Signup_with_blank_optional_fields_stores_nulls()
    {
        var client = factory.CreateClient();
        var email = AuthHelper.NewEmail();

        var res = await client.PostAsJsonAsync("/api/auth/signup", new
        {
            email,
            password = AuthHelper.DefaultPassword,
            displayName = "Jane Doe",
            gitHubUsername = "   ",
            roleTitle = ""
        });

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var tokens = await client.LoginForTokensAsync(email);
        client.UseBearer(tokens.AccessToken);

        var me = await GetMe(client);
        me.GitHubUsername.ShouldBeNull();
        me.RoleTitle.ShouldBeNull();
    }

    [Theory]
    [InlineData("", "Passw0rd!123", "Jane Doe")]
    [InlineData("user@test.local", "", "Jane Doe")]
    [InlineData("user@test.local", "Passw0rd!123", "   ")]
    public async Task Signup_missing_required_fields_returns_400(
        string email, string password, string displayName)
    {
        var client = factory.CreateClient();

        var res = await client.PostAsJsonAsync("/api/auth/signup", new
        {
            email,
            password,
            displayName,
            gitHubUsername = (string?)null,
            roleTitle = (string?)null
        });

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Signup_duplicate_email_returns_400()
    {
        var client = factory.CreateClient();
        var email = AuthHelper.NewEmail();
        (await client.RegisterAsync(email)).EnsureSuccessStatusCode();

        var res = await client.PostAsJsonAsync("/api/auth/signup", new
        {
            email,
            password = AuthHelper.DefaultPassword,
            displayName = "Duplicate User",
            gitHubUsername = (string?)null,
            roleTitle = (string?)null
        });

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- Aktualizacja profilu (/api/me GET & PUT) ----------

    // Co testuje: odczyt i aktualizację pól profilu zalogowanego użytkownika oraz walidację pustego DisplayName.
    // Po co: gwarantuje spójność modalu ustawień konta (AccountModal) z backendem.
    [Fact]
    public async Task Put_me_updates_and_normalizes_profile()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var res = await client.PutAsJsonAsync("/api/me", new
        {
            displayName = "  Updated Name  ",
            gitHubUsername = "@new-handle",
            roleTitle = "  Tech Lead  "
        });

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated = (await res.Content.ReadFromJsonAsync<MeDto>())!;
        updated.DisplayName.ShouldBe("Updated Name");
        updated.GitHubUsername.ShouldBe("new-handle");
        updated.RoleTitle.ShouldBe("Tech Lead");

        var fetched = await GetMe(client);
        fetched.ShouldBe(updated);
    }

    [Fact]
    public async Task Put_me_with_blank_display_name_returns_400()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var res = await client.PutAsJsonAsync("/api/me", new
        {
            displayName = "   ",
            gitHubUsername = "handle",
            roleTitle = "Dev"
        });

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- Zmiana adresu e-mail (/api/me/email) ----------

    // Co testuje: zmianę adresu e-mail i nazwy użytkownika po podaniu poprawnego hasła oraz obsługę błędów 400/409.
    // Po co: chroni przed przejęciem konta bez znajomości hasła oraz przed kolizją z istniejącym e-mailem.
    [Fact]
    public async Task Change_email_updates_email_and_username_for_future_logins()
    {
        var oldEmail = AuthHelper.NewEmail();
        var newEmail = AuthHelper.NewEmail();
        var client = await factory.CreateAuthenticatedClientAsync(oldEmail);

        var res = await client.PostAsJsonAsync("/api/me/email", new
        {
            newEmail = $"  {newEmail}  ",
            currentPassword = AuthHelper.DefaultPassword
        });

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var dto = (await res.Content.ReadFromJsonAsync<MeDto>())!;
        dto.Email.ShouldBe(newEmail);

        var anon = factory.CreateClient();
        (await anon.LoginAsync(newEmail)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await anon.LoginAsync(oldEmail)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Change_email_with_wrong_password_returns_400()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var res = await client.PostAsJsonAsync("/api/me/email", new
        {
            newEmail = AuthHelper.NewEmail(),
            currentPassword = "Wr0ng!Password"
        });

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Change_email_to_current_email_returns_400()
    {
        var email = AuthHelper.NewEmail();
        var client = await factory.CreateAuthenticatedClientAsync(email);

        var res = await client.PostAsJsonAsync("/api/me/email", new
        {
            newEmail = email.ToUpperInvariant(),
            currentPassword = AuthHelper.DefaultPassword
        });

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Change_email_to_address_already_in_use_returns_409()
    {
        var takenEmail = AuthHelper.NewEmail();
        var anon = factory.CreateClient();
        (await anon.RegisterAsync(takenEmail)).EnsureSuccessStatusCode();

        var client = await factory.CreateAuthenticatedClientAsync();
        var res = await client.PostAsJsonAsync("/api/me/email", new
        {
            newEmail = takenEmail,
            currentPassword = AuthHelper.DefaultPassword
        });

        res.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    // ---------- /api/me/password ----------

    [Fact]
    public async Task Change_password_returns_204_and_updates_credentials()
    {
        var email = AuthHelper.NewEmail();
        const string newPassword = "N3w!Password789";
        var client = await factory.CreateAuthenticatedClientAsync(email);

        var res = await client.PostAsJsonAsync("/api/me/password", new
        {
            currentPassword = AuthHelper.DefaultPassword,
            newPassword
        });

        res.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var anon = factory.CreateClient();
        (await anon.LoginAsync(email, newPassword)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await anon.LoginAsync(email, AuthHelper.DefaultPassword)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Change_password_with_wrong_current_password_returns_400()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var res = await client.PostAsJsonAsync("/api/me/password", new
        {
            currentPassword = "Wr0ng!Password",
            newPassword = "N3w!Password789"
        });

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- Własny reset hasła (/api/auth/forgot-password & /reset-password) ----------

    // Co testuje: możliwość resetu hasła także dla użytkowników bez potwierdzonego e-maila (w przeciwieństwie do domyślnego Identity).
    // Po co: dopasowuje proces odzyskiwania hasła do środowiska bez produkcyjnej bramki SMTP.
    [Fact]
    public async Task Custom_forgot_and_reset_password_works_even_without_confirmed_email()
    {
        // Unlike Identity's /forgotPassword, your custom /forgot-password sends codes to unconfirmed users too
        var client = factory.CreateClient();
        var email = AuthHelper.NewEmail();
        const string newPassword = "N3w!Password789";
        (await client.RegisterAsync(email)).EnsureSuccessStatusCode();

        var forgotRes = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email });
        forgotRes.StatusCode.ShouldBe(HttpStatusCode.OK);

        var resetCode = factory.Emails.Sent
            .Last(e => e.Email == email && e.Kind == "reset-code")
            .Payload;

        var resetRes = await client.PostAsJsonAsync("/api/auth/reset-password", new
        {
            email,
            resetCode,
            newPassword
        });

        resetRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.LoginAsync(email, newPassword)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.LoginAsync(email, AuthHelper.DefaultPassword)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Custom_forgot_password_for_unknown_email_returns_200_without_sending_email()
    {
        var client = factory.CreateClient();
        var email = AuthHelper.NewEmail();

        var res = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email });

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        factory.Emails.Sent.ShouldNotContain(e => e.Email == email);
    }

    [Fact]
    public async Task Custom_reset_password_with_invalid_token_returns_400()
    {
        var client = factory.CreateClient();
        var email = AuthHelper.NewEmail();
        (await client.RegisterAsync(email)).EnsureSuccessStatusCode();

        var res = await client.PostAsJsonAsync("/api/auth/reset-password", new
        {
            email,
            resetCode = "invalid-token",
            newPassword = "N3w!Password789"
        });

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- Authorization on /api/me ----------

    [Theory]
    [InlineData("GET", "/api/me")]
    [InlineData("PUT", "/api/me")]
    [InlineData("POST", "/api/me/email")]
    [InlineData("POST", "/api/me/password")]
    public async Task Me_endpoints_without_token_return_401(string method, string path)
    {
        var client = factory.CreateClient();
        var req = new HttpRequestMessage(new HttpMethod(method), path);
        if (method != "GET") req.Content = JsonContent.Create(new { });

        var res = await client.SendAsync(req);

        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static async Task<MeDto> GetMe(HttpClient client)
    {
        var res = await client.GetAsync("/api/me");
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<MeDto>())!;
    }
}