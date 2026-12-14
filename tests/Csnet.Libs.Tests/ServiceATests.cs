using Csnet.LibA;

namespace Csnet.Libs.Tests;

public class ServiceATests
{
    [Fact]
    public void Hello_ReturnsLibAMessage()
    {
        var result = new ServiceA().Hello();

        Assert.Equal("Hello World from LibA", result);
    }

    [Fact]
    public void HelloFromShared_ReturnsSharedPackageMessage()
    {
        var result = new ServiceA().HelloFromShared();

        Assert.Equal("Hello World from Csnet.Shared", result);
    }
}
