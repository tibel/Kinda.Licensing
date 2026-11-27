using System;
using System.Threading;
using System.Threading.Tasks;

namespace Kinda.Licensing;

/// <summary>Rejects validation when the local system clock differs from a recently fetched trusted time.</summary>
public sealed class LicenseSystemClockRule : ILicenseValidationRule
{
    private static readonly TimeSpan DefaultMaximumClockSkew = TimeSpan.FromMinutes(5);

    private readonly DateTimeOffset _trustedTimeAtCreation;
    private readonly long _monotonicTimestamp;
    private readonly TimeSpan _maximumClockSkew;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a rule with five minutes of allowed clock skew.</summary>
    /// <param name="trustedUtcNow">The UTC time recently obtained from a trusted source.</param>
    public LicenseSystemClockRule(DateTimeOffset trustedUtcNow)
        : this(trustedUtcNow, DefaultMaximumClockSkew, TimeProvider.System)
    {
    }

    /// <summary>Initializes a rule with five minutes of allowed clock skew and a specified time provider.</summary>
    /// <param name="trustedUtcNow">The UTC time recently obtained from a trusted source.</param>
    /// <param name="timeProvider">The time provider used to read the local UTC clock and monotonic timestamp.</param>
    /// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> is <see langword="null"/>.</exception>
    public LicenseSystemClockRule(DateTimeOffset trustedUtcNow, TimeProvider timeProvider)
        : this(trustedUtcNow, DefaultMaximumClockSkew, timeProvider)
    {
    }

    /// <summary>Initializes a rule with a specified maximum difference from the trusted time.</summary>
    /// <param name="trustedUtcNow">The UTC time recently obtained from a trusted source.</param>
    /// <param name="maximumClockSkew">The maximum allowed difference; must not be negative.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumClockSkew"/> is negative.</exception>
    public LicenseSystemClockRule(DateTimeOffset trustedUtcNow, TimeSpan maximumClockSkew)
        : this(trustedUtcNow, maximumClockSkew, TimeProvider.System)
    {
    }

    /// <summary>Initializes a rule with a specified maximum difference from the trusted time and a time provider.</summary>
    /// <param name="trustedUtcNow">The UTC time recently obtained from a trusted source.</param>
    /// <param name="maximumClockSkew">The maximum allowed difference; must not be negative.</param>
    /// <param name="timeProvider">The time provider used to read the local UTC clock and monotonic timestamp.</param>
    /// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumClockSkew"/> is negative.</exception>
    public LicenseSystemClockRule(DateTimeOffset trustedUtcNow, TimeSpan maximumClockSkew, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (maximumClockSkew < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(maximumClockSkew));

        _timeProvider = timeProvider;
        _trustedTimeAtCreation = trustedUtcNow.ToUniversalTime();
        _monotonicTimestamp = timeProvider.GetTimestamp();
        _maximumClockSkew = maximumClockSkew;
    }

    /// <summary>Checks that the local clock remains within the configured skew of the trusted time.</summary>
    /// <param name="licenseCriteria">The criteria being validated.</param>
    /// <param name="cancellationToken">A token that can cancel the validation.</param>
    /// <returns>A task that represents the asynchronous validation operation.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="licenseCriteria"/> is <see langword="null"/>.</exception>
    /// <exception cref="LicenseViolationException">The local system clock differs from the trusted time by more than the allowed skew.</exception>
    public ValueTask ValidateAsync(LicenseCriteria licenseCriteria, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(licenseCriteria);
        cancellationToken.ThrowIfCancellationRequested();

        var trustedNow = _trustedTimeAtCreation + _timeProvider.GetElapsedTime(_monotonicTimestamp);
        var clockDifference = (_timeProvider.GetUtcNow() - trustedNow).Duration();
        if (clockDifference > _maximumClockSkew)
            throw new LicenseViolationException("The local system clock differs from the trusted online time.");

        return ValueTask.CompletedTask;
    }
}
