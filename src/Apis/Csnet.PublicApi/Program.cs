using Csnet.LibC;
using Csnet.PublicApi.Options;

namespace Csnet.PublicApi;

public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Config source 3: one file per key, mounted at runtime (Docker/Kubernetes secrets).
        // e.g. /run/secrets/ExternalApi__ApiKey -> ExternalApi:ApiKey
        builder.Configuration.AddKeyPerFile("/run/secrets", optional: true);

        builder.Services.Configure<ExternalApiOptions>(
            builder.Configuration.GetSection(ExternalApiOptions.SectionName));

        var app = builder.Build();

        app.MapGet("", () => new ServiceC().Hello());

        app.Run();
    }
}
