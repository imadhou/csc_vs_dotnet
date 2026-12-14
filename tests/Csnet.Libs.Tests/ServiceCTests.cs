using Csnet.LibC;

namespace Csnet.Libs.Tests;

public class ServiceCTests
{
    [Fact]
    public void Hello_CallsLibBAndLibA()
    {
        var result = new ServiceC().Hello();

        Assert.Equal("Hello World from LibC -> Hello World from LibB -> Hello World from LibA", result);
    }
}
