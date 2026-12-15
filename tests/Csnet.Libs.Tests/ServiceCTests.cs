using Csnet.LibC;

namespace Csnet.Libs.Tests;

public class ServiceCTests
{
    [Fact]
    public void Hello_CallsLibBLibAAndShared()
    {
        var result = new ServiceC().Hello();

        Assert.Equal("Hello World from LibC -> Hello World from LibB -> Hello World from LibA -> Hello World from Csnet.Shared", result);
    }
}
