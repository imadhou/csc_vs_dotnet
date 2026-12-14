using Microsoft.AspNetCore.Mvc.Testing;

namespace Csnet.Apis.Tests;

public class PublicApiTests(WebApplicationFactory<Csnet.PublicApi.Program> factory)
    : IClassFixture<WebApplicationFactory<Csnet.PublicApi.Program>>
{
    [Fact]
    public async Task GetHello_ReturnsLibCMessage()
    {
        var client = factory.CreateClient();

        var result = await client.GetStringAsync("/hello");

        Assert.StartsWith("Hello World from LibC", result);
    }
}
