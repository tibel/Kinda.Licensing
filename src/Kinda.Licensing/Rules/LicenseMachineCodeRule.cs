using System;
using System.Threading;
using System.Threading.Tasks;

namespace Kinda.Licensing;

/// <summary>Validates that a license is bound to an application-supplied device identifier.</summary>
public sealed class LicenseMachineCodeRule : ILicenseValidationRule
{
    private readonly string _machineCode;

    /// <summary>Initializes the rule for the specified application-supplied device identifier.</summary>
    /// <param name="deviceId">The stable device identifier supplied by the host application.</param>
    /// <exception cref="ArgumentException"><paramref name="deviceId"/> is null, empty, or whitespace.</exception>
    public LicenseMachineCodeRule(string deviceId)
    {
        _machineCode = MachineCodeGenerator.Generate(deviceId);
    }

    /// <summary>Validates the machine code stored in the license metadata.</summary>
    /// <param name="licenseCriteria">The criteria to validate.</param>
    /// <param name="cancellationToken">A token that can cancel the validation.</param>
    /// <returns>A task that represents the asynchronous validation operation.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="licenseCriteria"/> is null.</exception>
    /// <exception cref="LicenseViolationException">The license has no matching machine code.</exception>
    public ValueTask ValidateAsync(LicenseCriteria licenseCriteria, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(licenseCriteria);
        cancellationToken.ThrowIfCancellationRequested();

        if (licenseCriteria.MetaData is null ||
            !licenseCriteria.MetaData.TryGetValue(MachineCodeGenerator.MetadataKey, out var machineCode) ||
            !string.Equals(machineCode, _machineCode, StringComparison.Ordinal))
            throw new LicenseViolationException("License is not valid for this device.");

        return ValueTask.CompletedTask;
    }
}
