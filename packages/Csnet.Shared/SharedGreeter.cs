namespace Csnet.Shared;

public class SharedGreeter
{
    public string Hello()
    {
        var message = "Hello World from Csnet.Shared";
        Console.WriteLine(message);
        return message;
    }
}
