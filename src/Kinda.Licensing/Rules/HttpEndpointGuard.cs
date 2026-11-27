using System;
using System.Net.Http;

namespace Kinda.Licensing;

internal static class HttpEndpointGuard
{
    public static void ValidateHttpsEndpoint(Uri endpoint, string paramName)
    {
        ArgumentNullException.ThrowIfNull(endpoint, paramName);
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException("The endpoint must be an absolute HTTPS URI.", paramName);
    }

    public static void EnsureSameHttpsAuthority(HttpResponseMessage response, Uri expectedEndpoint)
    {
        if ((int)response.StatusCode is >= 300 and < 400)
            throw new InvalidOperationException(
                "The endpoint returned a redirect. Configure the HTTP client to disable automatic redirects.");

        var responseUri = response.RequestMessage?.RequestUri
            ?? throw new InvalidOperationException("The HTTP response has no request URI.");
        if (responseUri.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(responseUri.IdnHost, expectedEndpoint.IdnHost, StringComparison.OrdinalIgnoreCase) ||
            responseUri.Port != expectedEndpoint.Port)
            throw new InvalidOperationException("The endpoint redirected to another authority.");
    }
}
