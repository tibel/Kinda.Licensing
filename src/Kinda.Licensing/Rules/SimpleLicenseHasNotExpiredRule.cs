using System;
using System.Threading;
using System.Threading.Tasks;

namespace Kinda.Licensing;

/// <summary>Rejects licenses whose expiration date is in the past.</summary>
public sealed class SimpleLicenseHasNotExpiredRule : ILicenseValidationRule
{
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a rule using the system UTC clock.</summary>
    public SimpleLicenseHasNotExpiredRule()
        : this(TimeProvider.System)
    {
    }

    /// <summary>Initializes a rule using a specified time provider.</summary>
    /// <param name="timeProvider">The time provider used to read the current UTC time.</param>
    /// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> is <see langword="null"/>.</exception>
    public SimpleLicenseHasNotExpiredRule(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
    }

    /// <summary>Checks that the license has not expired.</summary>
    /// <param name="licenseCriteria">The criteria to validate.</param>
    /// <param name="cancellationToken">A token that can cancel the validation.</param>
    /// <returns>A task that represents the asynchronous validation operation.</returns>
    /// <exception cref="LicenseExpiredException">The license has expired.</exception>
    public ValueTask ValidateAsync(LicenseCriteria licenseCriteria, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(licenseCriteria);
        cancellationToken.ThrowIfCancellationRequested();

        if (_timeProvider.GetUtcNow() > licenseCriteria.ExpirationDate)
        {
            throw new LicenseExpiredException(string.Format("License expired on {0:O}", licenseCriteria.ExpirationDate));
        }

        return ValueTask.CompletedTask;
    }
}
