using System.Threading;
using System.Threading.Tasks;

namespace Kinda.Licensing;

/// <summary>Defines a rule that validates license criteria.</summary>
public interface ILicenseValidationRule
{
    /// <summary>Validates the specified criteria.</summary>
    /// <param name="licenseCriteria">The criteria to validate.</param>
    /// <param name="cancellationToken">A token that can cancel the validation.</param>
    /// <returns>A task that represents the asynchronous validation operation.</returns>
    /// <exception cref="LicenseViolationException">The criteria violates this rule.</exception>
    ValueTask ValidateAsync(LicenseCriteria licenseCriteria, CancellationToken cancellationToken = default);
}
