using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Kinda.Licensing;

/// <summary>Rejects licenses whose identifiers appear in a JSON revocation list fetched from a trusted HTTPS endpoint.</summary>
/// <remarks>
/// The endpoint-only constructor uses a shared client with automatic redirects disabled. If injecting an
/// <see cref="HttpClient"/>, use <see cref="LicenseHttpClient.Create"/> or configure its handler with automatic redirects disabled.
/// Revocation responses are limited to one MiB.
/// </remarks>
public sealed partial class HttpLicenseRevocationRule : ILicenseValidationRule
{
    private const long DefaultMaximumRevocationListBytes = 1_048_576;

    private readonly HttpClient _httpClient;
    private readonly Uri _endpoint;
    private readonly long _maximumResponseBytes;

    /// <summary>Initializes a rule that queries the specified HTTPS endpoint using a safe shared HTTP client.</summary>
    /// <param name="endpoint">The trusted absolute HTTPS endpoint returning a JSON array of revoked license GUIDs.</param>
    /// <param name="maximumResponseBytes">The maximum response size in bytes; defaults to one MiB.</param>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="endpoint"/> is not an absolute HTTPS URI.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumResponseBytes"/> is not positive.</exception>
    public HttpLicenseRevocationRule(
        Uri endpoint,
        long maximumResponseBytes = DefaultMaximumRevocationListBytes)
        : this(LicenseHttpClient.SharedClient, endpoint, maximumResponseBytes)
    {
    }

    /// <summary>Initializes a rule that queries the specified HTTPS endpoint for revoked license identifiers.</summary>
    /// <param name="httpClient">The caller-owned HTTP client; its handler must have automatic redirects disabled.</param>
    /// <param name="endpoint">The trusted absolute HTTPS endpoint returning a JSON array of revoked license GUIDs.</param>
    /// <param name="maximumResponseBytes">The maximum response size in bytes; defaults to one MiB.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="endpoint"/> is not an absolute HTTPS URI.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumResponseBytes"/> is not positive.</exception>
    public HttpLicenseRevocationRule(
        HttpClient httpClient,
        Uri endpoint,
        long maximumResponseBytes = DefaultMaximumRevocationListBytes)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        HttpEndpointGuard.ValidateHttpsEndpoint(endpoint, nameof(endpoint));
        if (maximumResponseBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maximumResponseBytes));

        _httpClient = httpClient;
        _endpoint = endpoint;
        _maximumResponseBytes = maximumResponseBytes;
    }

    /// <summary>Queries the HTTPS endpoint and rejects the license if its identifier is in the returned revocation list.</summary>
    /// <param name="licenseCriteria">The criteria to validate.</param>
    /// <param name="cancellationToken">A token that can cancel the request.</param>
    /// <returns>A task that represents the asynchronous validation operation.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="licenseCriteria"/> is <see langword="null"/>.</exception>
    /// <exception cref="LicenseViolationException">The license has been revoked.</exception>
    /// <exception cref="HttpRequestException">The request fails, the endpoint returns a non-success status, or the response exceeds the configured size limit.</exception>
    /// <exception cref="InvalidOperationException">The endpoint redirects, the response is from another authority, or the payload is invalid.</exception>
    /// <exception cref="OperationCanceledException">The request is canceled or times out.</exception>
    public async ValueTask ValidateAsync(LicenseCriteria licenseCriteria, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(licenseCriteria);
        cancellationToken.ThrowIfCancellationRequested();

        using var request = new HttpRequestMessage(HttpMethod.Get, _endpoint);
        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        HttpEndpointGuard.EnsureSameHttpsAuthority(response, _endpoint);
        response.EnsureSuccessStatusCode();

        await response.Content.LoadIntoBufferAsync(_maximumResponseBytes, cancellationToken)
            .ConfigureAwait(false);
        var revokedIds = await response.Content.ReadFromJsonAsync(
            RevocationJsonContext.Default.GuidArray,
            cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The revocation response payload was null.");

        if (revokedIds.Contains(licenseCriteria.Id))
            throw new LicenseViolationException("License has been revoked.");
    }

    [JsonSerializable(typeof(Guid[]))]
    private sealed partial class RevocationJsonContext : JsonSerializerContext;
}
