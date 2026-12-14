using Csnet.LibB;
using Csnet.PrivateApi.Options;

namespace Csnet.PrivateApi;

public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.Configure<ExternalApiOptions>(
            builder.Configuration.GetSection(ExternalApiOptions.SectionName));

        var app = builder.Build();

        app.MapGet("", () => new ServiceB().Hello());

        app.Run();
    }
}
