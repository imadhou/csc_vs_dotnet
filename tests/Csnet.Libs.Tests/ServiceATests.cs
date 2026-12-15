using Csnet.LibA;

namespace Csnet.Libs.Tests;

public class ServiceATests
{
    [Fact]
    public void Hello_CallsShared()
    {
        var result = new ServiceA().Hello();

        Assert.Equal("Hello World from LibA -> Hello World from Csnet.Shared", result);
    }
}
