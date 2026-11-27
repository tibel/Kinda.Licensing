using System.Net.Http;

namespace Kinda.Licensing;

/// <summary>Creates HTTP clients with safe redirect handling for license validation endpoints.</summary>
public static class LicenseHttpClient
{
    internal static HttpClient SharedClient { get; } = Create();

    /// <summary>Creates a caller-owned client that does not automatically follow redirects.</summary>
    /// <returns>A new HTTP client. The caller must dispose it.</returns>
    public static HttpClient Create() => new(new HttpClientHandler
    {
        AllowAutoRedirect = false
    });
}
