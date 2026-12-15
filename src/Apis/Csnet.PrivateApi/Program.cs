using Csnet.LibB;
using Csnet.PrivateApi.Options;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Csnet.PrivateApi;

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

        // Database (config source 2: env var ConnectionStrings__Default).
        // Created on first use, so the app still starts (and "/" still works) without a DB.
        builder.Services.AddSingleton(sp =>
            NpgsqlDataSource.Create(
                sp.GetRequiredService<IConfiguration>().GetConnectionString("Default")
                ?? throw new InvalidOperationException("ConnectionStrings:Default is not set.")));

        // External API: base address, timeout and API key from ExternalApiOptions.
        builder.Services.AddHttpClient(ExternalApiOptions.SectionName, (sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<ExternalApiOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
            client.DefaultRequestHeaders.Add("X-Api-Key", options.ApiKey);
        });

        var app = builder.Build();

        app.MapGet("", () => new ServiceB().Hello());

        // Reads this API's row from the "greetings" table (seeded by deploy/db/init.sql).
        app.MapGet("/db", async (NpgsqlDataSource db) =>
        {
            await using var command = db.CreateCommand("SELECT message FROM greetings WHERE api = $1");
            command.Parameters.Add(new NpgsqlParameter { Value = "private" });

            return await command.ExecuteScalarAsync() is string message
                ? Results.Text(message)
                : Results.NotFound();
        });

        // Calls GET {ExternalApi:BaseUrl}/hello with the X-Api-Key header.
        app.MapGet("/external", async (IHttpClientFactory httpClientFactory) =>
        {
            var client = httpClientFactory.CreateClient(ExternalApiOptions.SectionName);
            using var response = await client.GetAsync("hello");
            var body = await response.Content.ReadAsStringAsync();

            return response.IsSuccessStatusCode
                ? Results.Text(body)
                : Results.Problem(
                    $"External API returned {(int)response.StatusCode}: {body}",
                    statusCode: StatusCodes.Status502BadGateway);
        });

        app.Run();
    }
}
