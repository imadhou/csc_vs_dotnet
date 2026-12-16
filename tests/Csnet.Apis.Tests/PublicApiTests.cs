using Microsoft.AspNetCore.Mvc.Testing;

namespace Csnet.Apis.Tests;

public class PublicApiTests(WebApplicationFactory<Csnet.PublicApi.Program> factory)
    : IClassFixture<WebApplicationFactory<Csnet.PublicApi.Program>>
{
    [Fact]
    public async Task GetRoot_ReturnsLibCMessage()
    {
        var client = factory.CreateClient();

        var result = await client.GetStringAsync("/");

        Assert.StartsWith("Hello World from LibC", result);
    }
}

