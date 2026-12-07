using System.Net.Http.Headers;
using System.Net.Http.Json;

public static class AuthHelper
{
    public static async Task<HttpClient> CreateAuthenticatedClientAsync(
        this ApiFactory factory, string? email = null, string password = "Passw0rd!123")
    {
        email ??= $"user-{Guid.NewGuid():N}@test.local";
        var client = factory.CreateClient();

        var reg = await client.PostAsJsonAsync("/register", new { email, password });
        reg.EnsureSuccessStatusCode();

        var login = await client.PostAsJsonAsync("/login", new { email, password });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<LoginResponse>())!.AccessToken;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private record LoginResponse(string AccessToken);
}