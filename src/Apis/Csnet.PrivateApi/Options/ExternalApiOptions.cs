namespace Csnet.PrivateApi.Options;

public class ExternalApiOptions
{
    public const string SectionName = "ExternalApi";

    public string BaseUrl { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 10;
    public string ApiKey { get; set; } = string.Empty;
}
