using System.Net;
using System.Net.Http.Json;
using Shouldly;

namespace AgentHub.Api.IntegrationTests.Auth;

/// <summary>
/// Testy integracyjne uwierzytelniania opartego na ASP.NET Core Identity (/api/auth/*).
/// Cel: weryfikacja rejestracji, polityki haseł, logowania i odświeżania tokenów Bearer, potwierdzania e-maila,
/// resetu hasła (bez enumeracji użytkowników), zarządzania kontem (/manage/info, /manage/2fa) oraz ochrony przed dostępem bez tokena (401).
/// </summary>
public class AuthTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    // ---------- Rejestracja (register) ----------

    // Co testuje: poprawną rejestrację użytkownika (HTTP 200) i wysyłkę e-maila potwierdzającego.
    // Po co: weryfikuje podstawowy punkt wejścia do systemu i integrację z IEmailSender.
    [Fact]
    public async Task Register_with_valid_data_returns_200_and_sends_confirmation_email()
    {
        var client = factory.CreateClient();
        var email = AuthHelper.NewEmail();

        var res = await client.RegisterAsync(email);

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        factory.Emails.Sent.ShouldContain(e => e.Email == email && e.Kind == "confirm");
    }

    [Fact]
    public async Task Register_duplicate_email_returns_400()
    {
        var client = factory.CreateClient();
        var email = AuthHelper.NewEmail();
        (await client.RegisterAsync(email)).EnsureSuccessStatusCode();

        var res = await client.RegisterAsync(email);

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await res.Content.ReadFromJsonAsync<ValidationProblem>();
        problem!.Errors.ShouldNotBeNull();
        problem.Errors.ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData("Ab1!")]             // too short
    [InlineData("alllowercase1!")]   // no uppercase
    [InlineData("NoDigitsHere!!")]   // no digit
    [InlineData("NoSpecial12345")]   // no non-alphanumeric
    public async Task Register_with_weak_password_returns_400(string password)
    {
        var client = factory.CreateClient();

        var res = await client.RegisterAsync(AuthHelper.NewEmail(), password);

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await res.Content.ReadFromJsonAsync<ValidationProblem>();
        problem!.Errors.ShouldNotBeNull();
        problem.Errors.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Register_with_invalid_email_returns_400()
    {
        var client = factory.CreateClient();

        var res = await client.RegisterAsync("not-an-email");

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- Logowanie i tokeny Bearer (login) ----------

    // Co testuje: uzyskanie pary AccessToken/RefreshToken dla poprawnych danych oraz odrzucanie błędnych haseł (401).
    // Po co: potwierdza poprawność wydawania tokenów uwierzytelniających przez ASP.NET Core Identity.
    [Fact]
    public async Task Login_with_valid_credentials_returns_tokens()
    {
        var client = factory.CreateClient();
        var email = AuthHelper.NewEmail();
        (await client.RegisterAsync(email)).EnsureSuccessStatusCode();

        var res = await client.LoginAsync(email);

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var tokens = await res.Content.ReadFromJsonAsync<TokenResponse>();
        tokens!.AccessToken.ShouldNotBeNullOrWhiteSpace();
        tokens.RefreshToken.ShouldNotBeNullOrWhiteSpace();
        tokens.ExpiresIn.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Login_with_wrong_password_returns_401()
    {
        var client = factory.CreateClient();
        var email = AuthHelper.NewEmail();
        (await client.RegisterAsync(email)).EnsureSuccessStatusCode();

        var res = await client.LoginAsync(email, "Wr0ng!Password");

        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Login_with_unknown_user_returns_401()
    {
        var client = factory.CreateClient();

        var res = await client.LoginAsync(AuthHelper.NewEmail());

        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Issued_access_token_grants_access_to_protected_endpoint()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var res = await client.GetAsync("/api/auth/manage/info");

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // ---------- Odświeżanie sesji (refresh) ----------

    // Co testuje: wymianę ważnego RefreshToken na nowy AccessToken akceptowany przez chronione endpointy.
    // Po co: umożliwia bezprzerwową pracę użytkownika z 60-minutowym timerem sesji na frontendzie.
    [Fact]
    public async Task Refresh_with_valid_token_returns_new_working_access_token()
    {
        var client = factory.CreateClient();
        var email = AuthHelper.NewEmail();
        (await client.RegisterAsync(email)).EnsureSuccessStatusCode();
        var tokens = await client.LoginForTokensAsync(email);

        var res = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = tokens.RefreshToken });

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var refreshed = (await res.Content.ReadFromJsonAsync<TokenResponse>())!;
        refreshed.AccessToken.ShouldNotBeNullOrWhiteSpace();

        var authed = factory.CreateClient();
        authed.UseBearer(refreshed.AccessToken);
        (await authed.GetAsync("/api/auth/manage/info")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Refresh_with_garbage_token_returns_401()
    {
        var client = factory.CreateClient();

        var res = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = "garbage" });

        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // ---------- email confirmation ----------

    [Fact]
    public async Task ConfirmEmail_with_link_from_email_confirms_the_account()
    {
        var client = factory.CreateClient();
        var email = AuthHelper.NewEmail();
        (await client.RegisterAsync(email)).EnsureSuccessStatusCode();
        client.UseBearer((await client.LoginForTokensAsync(email)).AccessToken);

        (await GetInfo(client)).IsEmailConfirmed.ShouldBeFalse();

        await factory.ConfirmEmailAsync(client, email);

        (await GetInfo(client)).IsEmailConfirmed.ShouldBeTrue();
    }

    [Fact]
    public async Task ConfirmEmail_with_invalid_code_returns_401()
    {
        var client = factory.CreateClient();

        var res = await client.GetAsync($"/api/auth/confirmEmail?userId={Guid.NewGuid()}&code=garbage");

        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ResendConfirmationEmail_sends_another_confirmation_mail()
    {
        var client = factory.CreateClient();
        var email = AuthHelper.NewEmail();
        (await client.RegisterAsync(email)).EnsureSuccessStatusCode();
        var before = factory.Emails.Sent.Count(e => e.Email == email && e.Kind == "confirm");

        var res = await client.PostAsJsonAsync("/api/auth/resendConfirmationEmail", new { email });

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        factory.Emails.Sent.Count(e => e.Email == email && e.Kind == "confirm").ShouldBe(before + 1);
    }

    // ---------- Odzyskiwanie hasła (forgot / reset password) ----------

    // Co testuje: zwracanie HTTP 200 dla nieznanego e-maila bez wysyłania wiadomości oraz pełny przepływ resetu hasła.
    // Po co: zapobiega enumeracji zarejestrowanych kont (user enumeration) i sprawdza zmianę hasła kodem z maila.
    [Fact]
    public async Task ForgotPassword_for_unknown_email_returns_200_and_sends_nothing()
    {
        var client = factory.CreateClient();
        var email = AuthHelper.NewEmail();

        var res = await client.PostAsJsonAsync("/api/auth/forgotPassword", new { email });

        res.StatusCode.ShouldBe(HttpStatusCode.OK); // no user enumeration
        factory.Emails.Sent.ShouldNotContain(e => e.Email == email);
    }

    [Fact]
    public async Task ForgotPassword_then_ResetPassword_changes_the_password()
    {
        var client = factory.CreateClient();
        var email = AuthHelper.NewEmail();
        const string newPassword = "N3w!Password456";
        (await client.RegisterAsync(email)).EnsureSuccessStatusCode();
        await factory.ConfirmEmailAsync(client, email); // Identity only sends reset mails to confirmed addresses

        (await client.PostAsJsonAsync("/api/auth/forgotPassword", new { email }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        var resetCode = factory.Emails.Sent.Last(e => e.Email == email && e.Kind == "reset-code").Payload;

        var reset = await client.PostAsJsonAsync("/api/auth/resetPassword",
            new { email, resetCode, newPassword });

        reset.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.LoginAsync(email, newPassword)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.LoginAsync(email, AuthHelper.DefaultPassword)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ResetPassword_with_invalid_code_returns_400()
    {
        var client = factory.CreateClient();
        var email = AuthHelper.NewEmail();
        (await client.RegisterAsync(email)).EnsureSuccessStatusCode();

        var res = await client.PostAsJsonAsync("/api/auth/resetPassword",
            new { email, resetCode = "garbage", newPassword = "N3w!Password456" });

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- manage/info ----------

    [Fact]
    public async Task ManageInfo_returns_the_registered_email()
    {
        var email = AuthHelper.NewEmail();
        var client = await factory.CreateAuthenticatedClientAsync(email);

        var info = await GetInfo(client);

        info.Email.ShouldBe(email);
        info.IsEmailConfirmed.ShouldBeFalse();
    }

    [Fact]
    public async Task ManageInfo_can_change_password()
    {
        var email = AuthHelper.NewEmail();
        const string newPassword = "N3w!Password456";
        var client = await factory.CreateAuthenticatedClientAsync(email);

        var res = await client.PostAsJsonAsync("/api/auth/manage/info",
            new { oldPassword = AuthHelper.DefaultPassword, newPassword });

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var anon = factory.CreateClient();
        (await anon.LoginAsync(email, newPassword)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await anon.LoginAsync(email, AuthHelper.DefaultPassword)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ManageInfo_change_password_with_wrong_old_password_returns_400()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var res = await client.PostAsJsonAsync("/api/auth/manage/info",
            new { oldPassword = "Wr0ng!Password", newPassword = "N3w!Password456" });

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- manage/2fa ----------

    [Fact]
    public async Task TwoFactor_status_is_disabled_by_default_and_exposes_a_shared_key()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var res = await client.PostAsJsonAsync("/api/auth/manage/2fa", new { });

        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = (await res.Content.ReadFromJsonAsync<TwoFactorResponse>())!;
        body.IsTwoFactorEnabled.ShouldBeFalse();
        body.SharedKey.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task TwoFactor_enable_with_wrong_code_returns_400()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var res = await client.PostAsJsonAsync("/api/auth/manage/2fa",
            new { enable = true, twoFactorCode = "000000" });

        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- Autoryzacja (brak/błędny token -> 401) ----------

    // Co testuje: odrzucanie żądań bez nagłówka Authorization lub z błędnym tokenem statusem 401 Unauthorized.
    // Po co: zapewnia, że żaden endpoint zarządzania kontem nie jest dostępny anonimowo.
    [Theory]
    [InlineData("GET", "/api/auth/manage/info")]
    [InlineData("POST", "/api/auth/manage/info")]
    [InlineData("POST", "/api/auth/manage/2fa")]
    public async Task Protected_auth_endpoints_without_token_return_401(string method, string path)
    {
        var client = factory.CreateClient();
        var req = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST") req.Content = JsonContent.Create(new { });

        var res = await client.SendAsync(req);

        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Garbage_bearer_token_returns_401()
    {
        var client = factory.CreateClient();
        client.UseBearer("not.a.jwt");

        var res = await client.GetAsync("/api/auth/manage/info");

        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static async Task<InfoResponse> GetInfo(HttpClient client)
    {
        var res = await client.GetAsync("/api/auth/manage/info");
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<InfoResponse>())!;
    }
}