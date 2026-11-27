using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Kinda.Licensing;

/// <summary>Rejects validation when the local system clock differs from the UTC time reported by a trusted HTTPS endpoint.</summary>
/// <remarks>
/// The endpoint-only constructor uses a shared client with automatic redirects disabled. If injecting an
/// <see cref="HttpClient"/>, use <see cref="LicenseHttpClient.Create"/> or configure its handler with automatic redirects disabled.
/// </remarks>
public sealed class HttpLicenseSystemClockRule : ILicenseValidationRule
{
    private static readonly TimeSpan DefaultMaximumClockSkew = TimeSpan.FromMinutes(5);

    private readonly HttpClient _httpClient;
    private readonly Uri _endpoint;
    private readonly TimeSpan _maximumClockSkew;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a rule using a shared HTTP client and five minutes of allowed clock skew.</summary>
    /// <param name="endpoint">The trusted absolute HTTPS endpoint to query.</param>
    /// <param name="maximumClockSkew">The maximum allowed difference; defaults to five minutes.</param>
    /// <param name="timeProvider">The time provider used to read the local UTC clock; defaults to the system provider.</param>
    /// <exception cref="ArgumentException"><paramref name="endpoint"/> is not an absolute HTTPS URI.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumClockSkew"/> is negative.</exception>
    public HttpLicenseSystemClockRule(
        Uri endpoint,
        TimeSpan? maximumClockSkew = null,
        TimeProvider? timeProvider = null)
        : this(
            LicenseHttpClient.SharedClient,
            endpoint,
            maximumClockSkew ?? DefaultMaximumClockSkew,
            timeProvider ?? TimeProvider.System)
    {
    }

    /// <summary>Initializes a rule with five minutes of allowed clock skew.</summary>
    /// <param name="httpClient">The caller-owned HTTP client.</param>
    /// <param name="endpoint">The trusted absolute HTTPS endpoint to query.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="endpoint"/> is not an absolute HTTPS URI.</exception>
    public HttpLicenseSystemClockRule(HttpClient httpClient, Uri endpoint)
        : this(httpClient, endpoint, DefaultMaximumClockSkew, TimeProvider.System)
    {
    }

    /// <summary>Initializes a rule with five minutes of allowed clock skew and a specified time provider.</summary>
    /// <param name="httpClient">The caller-owned HTTP client.</param>
    /// <param name="endpoint">The trusted absolute HTTPS endpoint to query.</param>
    /// <param name="timeProvider">The time provider used to read the local UTC clock.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="endpoint"/> is not an absolute HTTPS URI.</exception>
    public HttpLicenseSystemClockRule(HttpClient httpClient, Uri endpoint, TimeProvider timeProvider)
        : this(httpClient, endpoint, DefaultMaximumClockSkew, timeProvider)
    {
    }

    /// <summary>Initializes a rule with a specified maximum clock skew.</summary>
    /// <param name="httpClient">The caller-owned HTTP client.</param>
    /// <param name="endpoint">The trusted absolute HTTPS endpoint to query.</param>
    /// <param name="maximumClockSkew">The maximum allowed difference; must not be negative.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="endpoint"/> is not an absolute HTTPS URI.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumClockSkew"/> is negative.</exception>
    public HttpLicenseSystemClockRule(HttpClient httpClient, Uri endpoint, TimeSpan maximumClockSkew)
        : this(httpClient, endpoint, maximumClockSkew, TimeProvider.System)
    {
    }

    /// <summary>Initializes a rule with a specified maximum clock skew and time provider.</summary>
    /// <param name="httpClient">The caller-owned HTTP client.</param>
    /// <param name="endpoint">The trusted absolute HTTPS endpoint to query.</param>
    /// <param name="maximumClockSkew">The maximum allowed difference; must not be negative.</param>
    /// <param name="timeProvider">The time provider used to read the local UTC clock.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="endpoint"/> is not an absolute HTTPS URI.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumClockSkew"/> is negative.</exception>
    public HttpLicenseSystemClockRule(
        HttpClient httpClient,
        Uri endpoint,
        TimeSpan maximumClockSkew,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(timeProvider);
        HttpEndpointGuard.ValidateHttpsEndpoint(endpoint, nameof(endpoint));
        if (maximumClockSkew < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(maximumClockSkew));

        _httpClient = httpClient;
        _endpoint = endpoint;
        _maximumClockSkew = maximumClockSkew;
        _timeProvider = timeProvider;
    }

    /// <summary>Queries the HTTPS endpoint and verifies that the local system clock is within the allowed skew.</summary>
    /// <param name="licenseCriteria">The criteria being validated.</param>
    /// <param name="cancellationToken">A token that can cancel the request.</param>
    /// <returns>A task that represents the asynchronous validation operation.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="licenseCriteria"/> is <see langword="null"/>.</exception>
    /// <exception cref="LicenseViolationException">The local system clock differs from the trusted online time by more than the allowed skew.</exception>
    /// <exception cref="HttpRequestException">The request fails or the endpoint returns a non-success status.</exception>
    /// <exception cref="InvalidOperationException">The endpoint redirects, the response is from another authority, or it has no <c>Date</c> header.</exception>
    /// <exception cref="OperationCanceledException">The request is canceled or times out.</exception>
    public async ValueTask ValidateAsync(LicenseCriteria licenseCriteria, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(licenseCriteria);
        cancellationToken.ThrowIfCancellationRequested();

        var trustedNow = await GetUtcNowAsync(cancellationToken).ConfigureAwait(false);
        var clockDifference = (_timeProvider.GetUtcNow() - trustedNow).Duration();
        if (clockDifference > _maximumClockSkew)
            throw new LicenseViolationException("The local system clock differs from the trusted online time.");
    }

    private async Task<DateTimeOffset> GetUtcNowAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _endpoint);
        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        HttpEndpointGuard.EnsureSameHttpsAuthority(response, _endpoint);
        response.EnsureSuccessStatusCode();

        var date = response.Headers.Date
            ?? throw new InvalidOperationException("The HTTP response has no Date header.");
        return date.ToUniversalTime();
    }
}
