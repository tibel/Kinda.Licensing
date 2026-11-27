using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Kinda.Licensing;

/// <summary>Verifies signed licenses and applies validation rules.</summary>
public sealed class LicenseValidator
{
    /// <summary>Asynchronously verifies a license and applies each supplied validation rule.</summary>
    /// <param name="license">The signed license to validate.</param>
    /// <param name="publicKey">The caller-owned RSA public key trusted to verify the license.</param>
    /// <param name="validationRules">The rules to apply after signature verification.</param>
    /// <param name="cancellationToken">A token that can cancel validation.</param>
    /// <returns>The validated criteria.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="InvalidLicenseException">The license signature is missing, malformed, or invalid.</exception>
    /// <exception cref="AggregateException">One or more validation rules rejected the license; all supplied rules are evaluated.</exception>
    /// <exception cref="OperationCanceledException">The operation is canceled.</exception>
    public Task<LicenseCriteria> ValidateAsync(
        License license,
        RSA publicKey,
        IEnumerable<ILicenseValidationRule> validationRules,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(license);
        ArgumentNullException.ThrowIfNull(publicKey);
        ArgumentNullException.ThrowIfNull(validationRules);

        cancellationToken.ThrowIfCancellationRequested();

        if (!new DocumentSigning().Validate(license.Document, publicKey))
        {
            throw new InvalidLicenseException();
        }

        return ValidateRulesAsync(license, validationRules, cancellationToken);
    }

    /// <summary>Asynchronously verifies a license against multiple trusted keys, then applies each supplied validation rule.</summary>
    /// <param name="license">The signed license to validate.</param>
    /// <param name="publicKeys">Caller-owned trusted RSA public keys, including current and retiring keys during rotation.</param>
    /// <param name="validationRules">The rules to apply after signature verification.</param>
    /// <param name="cancellationToken">A token that can cancel validation.</param>
    /// <returns>The validated criteria.</returns>
    /// <exception cref="ArgumentNullException">An argument or key in <paramref name="publicKeys"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="publicKeys"/> contains no keys.</exception>
    /// <exception cref="InvalidLicenseException">The license signature is missing, malformed, or invalid for every supplied key.</exception>
    /// <exception cref="AggregateException">One or more validation rules rejected the license; all supplied rules are evaluated.</exception>
    /// <exception cref="OperationCanceledException">The operation is canceled.</exception>
    /// <remarks>Retain retiring public keys until leases signed by them have expired. Key storage and rotation remain the caller's responsibility.</remarks>
    public Task<LicenseCriteria> ValidateWithAnyPublicKeyAsync(
        License license,
        IEnumerable<RSA> publicKeys,
        IEnumerable<ILicenseValidationRule> validationRules,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(license);
        ArgumentNullException.ThrowIfNull(publicKeys);
        ArgumentNullException.ThrowIfNull(validationRules);

        cancellationToken.ThrowIfCancellationRequested();

        var keys = CollectPublicKeys(publicKeys);
        if (!HasValidSignature(license, keys))
            throw new InvalidLicenseException();

        return ValidateRulesAsync(license, validationRules, cancellationToken);
    }

    private static List<RSA> CollectPublicKeys(IEnumerable<RSA> publicKeys)
    {
        var keys = new List<RSA>();
        foreach (var publicKey in publicKeys)
        {
            ArgumentNullException.ThrowIfNull(publicKey);
            keys.Add(publicKey);
        }

        if (keys.Count == 0)
            throw new ArgumentException("At least one trusted public key is required.", nameof(publicKeys));

        return keys;
    }

    private static bool HasValidSignature(License license, List<RSA> publicKeys)
    {
        var documentSigning = new DocumentSigning();
        foreach (var publicKey in publicKeys)
        {
            if (documentSigning.Validate(license.Document, publicKey))
                return true;
        }

        return false;
    }

    private static async Task<LicenseCriteria> ValidateRulesAsync(
        License license,
        IEnumerable<ILicenseValidationRule> validationRules,
        CancellationToken cancellationToken)
    {
        var serializer = new LicenseCriteriaSerializer();
        var licenseCriteria = serializer.Deserialize(license.Document);

        var exceptions = new List<Exception>();

        foreach (var rule in validationRules)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await rule.ValidateAsync(licenseCriteria, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                exceptions.Add(exception);
            }
        }

        if (exceptions.Count > 0)
        {
            throw new AggregateException(exceptions);
        }

        return licenseCriteria;
    }
}
