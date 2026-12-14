using Csnet.LibB;

namespace Csnet.LibC;

public class ServiceC
{
    private readonly ServiceB _serviceB = new();

    public string Hello()
    {
        var message = $"Hello World from LibC -> {_serviceB.Hello()}";
        Console.WriteLine(message);
        return message;
    }
}
