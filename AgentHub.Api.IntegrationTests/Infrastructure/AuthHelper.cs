using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Web;
using Microsoft.AspNetCore.Mvc.Testing;

public record TokenResponse(string AccessToken, string RefreshToken, long ExpiresIn);
public record ValidationProblem(string? Title, int? Status, Dictionary<string, string[]>? Errors);
public record InfoResponse(string Email, bool IsEmailConfirmed);
public record TwoFactorResponse(string SharedKey, int RecoveryCodesLeft, bool IsTwoFactorEnabled, bool IsMachineRemembered);

/// <summary>
/// Metody pomocnicze dla testów integracyjnych uwierzytelniania (rejestracja, logowanie, ustawianie nagłówka Bearer
/// oraz automatyczne potwierdzanie adresu e-mail na podstawie wiadomości przechwyconych przez <see cref="FakeEmailSender"/>).
/// </summary>
public static class AuthHelper
{
    public const string DefaultPassword = "Passw0rd!123";

    public static string NewEmail() => $"user-{Guid.NewGuid():N}@test.local";

    public static Task<HttpResponseMessage> RegisterAsync(
        this HttpClient client, string email, string password = DefaultPassword) =>
        client.PostAsJsonAsync("/api/auth/register", new
        {
            email,
            password,
            displayName = "Test User",
            gitHubUsername = "test-user",
            roleTitle = "Developer"
        });

    public static Task<HttpResponseMessage> LoginAsync(
        this HttpClient client, string email, string password = DefaultPassword) =>
        client.PostAsJsonAsync("/api/auth/login", new { email, password });

    public static async Task<TokenResponse> LoginForTokensAsync(
        this HttpClient client, string email, string password = DefaultPassword)
    {
        var res = await client.LoginAsync(email, password);
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<TokenResponse>())!;
    }

    public static void UseBearer(this HttpClient client, string accessToken) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

    public static async Task ConfirmEmailAsync(this ApiFactory factory, HttpClient client, string email)
    {
        var link = factory.Emails.Sent.Last(e => e.Email == email && e.Kind == "confirm").Payload;
        var uri = new Uri(WebUtility.HtmlDecode(link));
        var q = HttpUtility.ParseQueryString(uri.Query);
        var res = await client.GetAsync(
            $"/api/auth/confirmEmail?userId={Uri.EscapeDataString(q["userId"]!)}&code={Uri.EscapeDataString(q["code"]!)}");
        res.EnsureSuccessStatusCode();
    }

    public static async Task<HttpClient> CreateAuthenticatedClientAsync(
            this WebApplicationFactory<Program> factory, string? email = null, string password = DefaultPassword)
    {
        email ??= NewEmail();
        var client = factory.CreateClient();

        (await client.RegisterAsync(email, password)).EnsureSuccessStatusCode();
        var tokens = await client.LoginForTokensAsync(email, password);

        client.UseBearer(tokens.AccessToken);
        return client;
    }
}