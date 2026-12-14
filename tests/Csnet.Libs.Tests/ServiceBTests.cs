using Csnet.LibB;

namespace Csnet.Libs.Tests;

public class ServiceBTests
{
    [Fact]
    public void Hello_CallsLibA()
    {
        var result = new ServiceB().Hello();

        Assert.Equal("Hello World from LibB -> Hello World from LibA", result);
    }
}
