using Csvars;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Csnet.Apis.Tests;

public class PrivateApiTests(WebApplicationFactory<Csnet.PrivateApi.Program> factory)
    : IClassFixture<WebApplicationFactory<Csnet.PrivateApi.Program>>
{
    [Fact]
    public async Task GetRoot_ReturnsLibBMessage()
    {
        Console.WriteLine("hhhhh");
        new ProcessInspector().Objects();
        var client = factory.CreateClient();

        var result = await client.GetStringAsync("/");

        Assert.StartsWith("Hello World from LibB", result);
    }
}
