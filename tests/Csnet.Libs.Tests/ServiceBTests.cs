using Csnet.LibB;

namespace Csnet.Libs.Tests;

public class ServiceBTests
{
    [Fact]
    public void Hello_CallsLibAAndShared()
    {
        var result = new ServiceB().Hello();

        Assert.Equal("Hello World from LibB -> Hello World from LibA -> Hello World from Csnet.Shared", result);
    }
}
