using Csnet.LibA;

namespace Csnet.LibB;

public class ServiceB
{
    private readonly ServiceA _serviceA = new();

    public string Hello()
    {
        var message = $"Hello World from LibB -> {_serviceA.Hello()}";
        Console.WriteLine(message);
        return message;
    }
}
