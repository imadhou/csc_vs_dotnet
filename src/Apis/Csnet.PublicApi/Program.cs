using Csnet.LibC;
using Csnet.PublicApi.Options;

namespace Csnet.PublicApi;

public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.Configure<ExternalApiOptions>(
            builder.Configuration.GetSection(ExternalApiOptions.SectionName));

        var app = builder.Build();

        app.MapGet("", () => new ServiceC().Hello());

        app.Run();
    }
}
