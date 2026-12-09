using System.Net;
using Shouldly;

/// <summary>
/// Podstawowy test dymny (smoke test) całego stosu ASP.NET Core API uruchamianego przez <see cref="ApiFactory"/>.
/// Cel: szybkie sprawdzenie, czy routing, uwierzytelnianie Bearer oraz baza danych SQLite startują poprawnie
/// (brak tokena -> 401, poprawny token -> 200 na /api/projects).
/// </summary>
public class SmokeTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    // Co testuje: czy anonimowe żądanie do /api/projects jest odrzucane kodem 401.
    // Po co: szybka weryfikacja, że middleware uwierzytelniania jest aktywny globalnie dla zasobów projektowych.
    [Fact]
    public async Task Protected_endpoint_without_token_returns_401()
    {
        var client = factory.CreateClient();
        var res = await client.GetAsync("/api/projects");
        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // Co testuje: czy zarejestrowany użytkownik z ważnym tokenem Bearer może pobrać listę projektów (200 OK).
    // Po co: weryfikuje pełne spięcie DI, bazy SQLite, migracji EF Core oraz serializacji JSON.
    [Fact]
    public async Task Registered_user_can_list_projects()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var res = await client.GetAsync("/api/projects");
        res.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}