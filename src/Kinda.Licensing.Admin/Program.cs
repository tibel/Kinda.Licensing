using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using Kinda.Licensing;

namespace Kinda.Licensing.Admin;

internal static class Program
{
    public static Task<int> Main(string[] args)
    {
        return BuildRootCommand().Parse(args).InvokeAsync();
    }

    private static RootCommand BuildRootCommand()
    {
        var privateKeyOption = new Option<string>("--private-key")
        {
            Description = "Issuer RSA private key in PEM format.",
            Required = true
        };
        var outputOption = new Option<string>("--output")
        {
            Description = "Path for the signed license XML.",
            Required = true
        };
        var typeOption = new Option<string>("--type")
        {
            Description = "License type.",
            Required = true
        };
        var expiresOption = new Option<string>("--expires")
        {
            Description = "License expiry as an ISO 8601 date-time.",
            Required = true
        };
        var metadataOption = new Option<string[]>("--metadata")
        {
            Description = "License metadata in name=value format; may be repeated.",
            AllowMultipleArgumentsPerToken = true
        };
        var publicKeyOutputOption = new Option<string>("--public-key-output")
        {
            Description = "Optional path for the exported public key in PEM format."
        };
        var deviceIdOption = new Option<string>("--device-id")
        {
            Description = "Optional stable device identifier supplied by the host; no hardware is collected."
        };

        var issueCommand = new Command("issue", "Issue a signed license with at most a seven-day lease.")
        {
            privateKeyOption,
            outputOption,
            typeOption,
            expiresOption,
            metadataOption,
            publicKeyOutputOption,
            deviceIdOption
        };
        issueCommand.SetAction((parseResult, cancellationToken) => ExecuteAsync(() => IssueAsync(
            RequiredValue(parseResult, privateKeyOption),
            RequiredValue(parseResult, outputOption),
            RequiredValue(parseResult, typeOption),
            RequiredValue(parseResult, expiresOption),
            parseResult.GetValue(publicKeyOutputOption),
            parseResult.GetValue(deviceIdOption),
            parseResult.GetValue(metadataOption) ?? [],
            cancellationToken)));

        var licenseOption = new Option<string>("--license")
        {
            Description = "Path to the license XML.",
            Required = true
        };
        var publicKeyOption = new Option<string>("--public-key")
        {
            Description = "Issuer RSA public key in PEM format.",
            Required = true
        };
        var inspectDeviceIdOption = new Option<string>("--device-id")
        {
            Description = "Optional stable device identifier to verify the license binding."
        };
        var inspectCommand = new Command("inspect", "Verify and display a license.")
        {
            licenseOption,
            publicKeyOption,
            inspectDeviceIdOption
        };
        inspectCommand.SetAction((parseResult, cancellationToken) => ExecuteAsync(() => InspectAsync(
            RequiredValue(parseResult, licenseOption),
            RequiredValue(parseResult, publicKeyOption),
            parseResult.GetValue(inspectDeviceIdOption),
            cancellationToken)));

        var rootCommand = new RootCommand("Issue and inspect signed Kinda.Licensing licenses.")
        {
            issueCommand,
            inspectCommand
        };
        return rootCommand;
    }

    private static async Task<int> ExecuteAsync(Func<Task<int>> action)
    {
        try
        {
            return await action();
        }
        catch (AggregateException exception)
        {
            foreach (var innerException in exception.InnerExceptions)
                Console.Error.WriteLine($"Error: {innerException.Message}");
            return 1;
        }
        catch (Exception exception) when (
            exception is ArgumentException or
            IOException or
            UnauthorizedAccessException or
            CryptographicException or
            XmlException or
            FormatException or
            InvalidOperationException or
            InvalidLicenseException or
            LicenseViolationException or
            KeyNotFoundException)
        {
            Console.Error.WriteLine($"Error: {exception.Message}");
            return 1;
        }
    }

    private static string RequiredValue(ParseResult parseResult, Option<string> option) =>
        parseResult.GetValue(option) ?? throw new InvalidOperationException($"Required option is missing: {option.Name}");

    private static async Task<int> IssueAsync(
        string privateKeyInput,
        string outputInput,
        string type,
        string expirationText,
        string? publicKeyOutput,
        string? deviceId,
        IReadOnlyList<string> metadataValues,
        CancellationToken cancellationToken)
    {
        var privateKeyPath = Path.GetFullPath(privateKeyInput);
        var outputPath = Path.GetFullPath(outputInput);
        if (publicKeyOutput is not null)
            publicKeyOutput = Path.GetFullPath(publicKeyOutput);

        if (string.IsNullOrWhiteSpace(type))
            throw new ArgumentException("License type cannot be empty.", "--type");
        if (!DateTimeOffset.TryParse(
                expirationText,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var expirationDate))
            throw new ArgumentException("--expires must be an ISO 8601 date-time.", "--expires");

        var metadata = ParseMetadata(metadataValues);
        if (deviceId is not null)
            metadata.Add(MachineCodeGenerator.MetadataKey, MachineCodeGenerator.Generate(deviceId));
        ValidateOutputPaths(privateKeyPath, outputPath, publicKeyOutput);

        var issueDate = DateTimeOffset.UtcNow;
        var criteria = new LicenseCriteria
        {
            Id = Guid.NewGuid(),
            IssueDate = issueDate,
            ExpirationDate = expirationDate,
            Type = type,
            MetaData = metadata
        };
        await new LicenseOfflineLeaseRule().ValidateAsync(criteria, cancellationToken);

        using var privateKey = RSA.Create();
        privateKey.ImportFromPem(await File.ReadAllTextAsync(privateKeyPath, cancellationToken));
        var license = new LicenseGenerator().Generate(privateKey, criteria);
        await new LicenseValidator().ValidateAsync(license, privateKey, [new LicenseOfflineLeaseRule()], cancellationToken);

        if (publicKeyOutput is not null)
            WriteNewTextFile(publicKeyOutput, privateKey.ExportSubjectPublicKeyInfoPem());

        using (var stream = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 4096, useAsync: true))
            await license.SaveAsync(stream, cancellationToken);

        Console.WriteLine($"Issued license {criteria.Id:D} to {outputPath}");
        return 0;
    }

    private static async Task<int> InspectAsync(
        string licenseInput,
        string publicKeyInput,
        string? deviceId,
        CancellationToken cancellationToken)
    {
        var licensePath = Path.GetFullPath(licenseInput);
        var publicKeyPath = Path.GetFullPath(publicKeyInput);

        var license = await License.LoadAsync(licensePath, cancellationToken);
        using var publicKey = RSA.Create();
        publicKey.ImportFromPem(await File.ReadAllTextAsync(publicKeyPath, cancellationToken));

        var validationRules = new List<ILicenseValidationRule> { new LicenseOfflineLeaseRule() };
        if (deviceId is not null)
            validationRules.Add(new LicenseMachineCodeRule(deviceId));

        var criteria = await new LicenseValidator().ValidateAsync(license, publicKey, validationRules, cancellationToken);

        Console.WriteLine($"Signature: valid");
        Console.WriteLine($"Id: {criteria.Id:D}");
        Console.WriteLine($"Type: {criteria.Type}");
        Console.WriteLine($"Issued: {criteria.IssueDate:O}");
        Console.WriteLine($"Expires: {criteria.ExpirationDate:O}");
        foreach (var item in criteria.MetaData.OrderBy(item => item.Key, StringComparer.Ordinal))
            Console.WriteLine($"Metadata {item.Key}: {item.Value}");
        return 0;
    }

    private static Dictionary<string, string> ParseMetadata(IEnumerable<string> values)
    {
        var metadata = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            var separator = value.IndexOf('=');
            if (separator <= 0)
                throw new ArgumentException("Metadata must use the format name=value.", "--metadata");

            var name = value[..separator];
            if (name is "Id" or "IssueDate" or "Type" or "ExpirationDate" or MachineCodeGenerator.MetadataKey)
                throw new ArgumentException($"Metadata name '{name}' is reserved.", "--metadata");

            XmlConvert.VerifyNCName(name);
            if (!metadata.TryAdd(name, value[(separator + 1)..]))
                throw new ArgumentException($"Metadata name '{name}' was specified more than once.", "--metadata");
        }

        return metadata;
    }

    private static void ValidateOutputPaths(string privateKeyPath, string outputPath, string? publicKeyOutput)
    {
        var paths = new List<string> { privateKeyPath, outputPath };
        if (publicKeyOutput is not null)
            paths.Add(publicKeyOutput);

        if (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Count)
            throw new ArgumentException("Input and output paths must be different.");
        if (File.Exists(outputPath))
            throw new IOException($"Refusing to overwrite existing file: {outputPath}");
        if (publicKeyOutput is not null && File.Exists(publicKeyOutput))
            throw new IOException($"Refusing to overwrite existing file: {publicKeyOutput}");
    }

    private static void WriteNewTextFile(string path, string content)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content);
    }
}
