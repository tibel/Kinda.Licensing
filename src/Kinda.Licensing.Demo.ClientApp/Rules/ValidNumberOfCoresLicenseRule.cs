using System;
using System.Threading;
using System.Threading.Tasks;

namespace Kinda.Licensing.Demo.ClientApp;

public class ValidNumberOfCoresLicenseRule : ILicenseValidationRule
{
    public ValueTask ValidateAsync(LicenseCriteria licenseCriteria, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(licenseCriteria);
        cancellationToken.ThrowIfCancellationRequested();

        var licensedCores = 0;

        if (licenseCriteria.MetaData.ContainsKey("LicensedCores"))
        {
            licensedCores = Convert.ToInt32(licenseCriteria.MetaData["LicensedCores"]);
        }

        if (Environment.ProcessorCount > licensedCores)
        {
            var message = string.Format("This license is only valid for {0} cores.", licensedCores);
            throw new LicensedCoresExceededException(message, Environment.ProcessorCount);
        }

        return ValueTask.CompletedTask;
    }
}
