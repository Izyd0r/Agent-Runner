using System.Net;
using Shouldly;

public class SmokeTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Protected_endpoint_without_token_returns_401()
    {
        var client = factory.CreateClient();
        var res = await client.GetAsync("/api/projects");
        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Registered_user_can_list_projects()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var res = await client.GetAsync("/api/projects");
        res.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}