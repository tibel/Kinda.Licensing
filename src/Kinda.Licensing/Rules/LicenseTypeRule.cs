using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Kinda.Licensing;

/// <summary>Validates that a license's <see cref="LicenseCriteria.Type"/> matches an allowed license type.</summary>
public sealed class LicenseTypeRule : ILicenseValidationRule
{
    private readonly HashSet<string> _allowedTypes;

    /// <summary>Initializes a rule accepting any of the specified license types.</summary>
    /// <param name="allowedTypes">The allowed license type names (compared using ordinal matching).</param>
    /// <exception cref="ArgumentNullException"><paramref name="allowedTypes"/> or an element is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="allowedTypes"/> is empty or contains whitespace-only values.</exception>
    public LicenseTypeRule(IEnumerable<string> allowedTypes)
        : this(allowedTypes, StringComparer.Ordinal)
    {
    }

    /// <summary>Initializes a rule accepting any of the specified license types using a custom string comparer.</summary>
    /// <param name="allowedTypes">The allowed license type names.</param>
    /// <param name="comparer">The comparer used to match license types.</param>
    /// <exception cref="ArgumentNullException"><paramref name="allowedTypes"/>, <paramref name="comparer"/>, or an element is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="allowedTypes"/> is empty or contains whitespace-only values.</exception>
    public LicenseTypeRule(IEnumerable<string> allowedTypes, StringComparer comparer)
    {
        ArgumentNullException.ThrowIfNull(allowedTypes);
        ArgumentNullException.ThrowIfNull(comparer);

        var set = new HashSet<string>(comparer);
        foreach (var type in allowedTypes)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(type, nameof(allowedTypes));
            set.Add(type);
        }

        if (set.Count == 0)
            throw new ArgumentException("At least one allowed license type is required.", nameof(allowedTypes));

        _allowedTypes = set;
    }

    /// <summary>Checks that the license type is in the allowed set.</summary>
    /// <param name="licenseCriteria">The criteria to validate.</param>
    /// <param name="cancellationToken">A token that can cancel the validation.</param>
    /// <returns>A task that represents the asynchronous validation operation.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="licenseCriteria"/> is <see langword="null"/>.</exception>
    /// <exception cref="LicenseViolationException">The license type is not allowed.</exception>
    public ValueTask ValidateAsync(LicenseCriteria licenseCriteria, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(licenseCriteria);
        cancellationToken.ThrowIfCancellationRequested();

        if (!_allowedTypes.Contains(licenseCriteria.Type))
            throw new LicenseViolationException($"License type '{licenseCriteria.Type}' is not allowed.");

        return ValueTask.CompletedTask;
    }
}
