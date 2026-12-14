using Csnet.Shared;

namespace Csnet.LibA;
public class ServiceA
{
    private readonly SharedGreeter _greeter;

    public ServiceA() : this(new SharedGreeter()) { }

    public ServiceA(SharedGreeter greeter)
    {
        _greeter = greeter;
    }

    public string Hello()
    {
        var message = $"Hello World from LibA -> {_greeter.Hello()}";
        Console.WriteLine(message);
        return message;
    }

}
