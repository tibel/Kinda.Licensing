using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace Kinda.Licensing.Tests;

public class LicenseTests
{
    [Test]
    public async Task LicenseCriteriaInitializesNonNullableProperties()
    {
        var criteria = new LicenseCriteria();

        await Assert.That(criteria.Type).IsEqualTo(string.Empty);
        await Assert.That(criteria.MetaData).IsNotNull();
        await Assert.That(criteria.MetaData.Count).IsEqualTo(0);
    }

    [Test]
    public async Task MachineCodeGeneratorCreatesStableSha256Code()
    {
        const string deviceId = "device-id-123";

        var machineCode = MachineCodeGenerator.Generate(deviceId);

        await Assert.That(machineCode)
            .IsEqualTo("C768C833D5591E7B6FAA18E883403B46F27FB1310CCEA7464479B2901A65C692");
        await Assert.That(MachineCodeGenerator.Generate(deviceId)).IsEqualTo(machineCode);
        await Assert.That(() => MachineCodeGenerator.Generate(" "))
            .ThrowsExactly<ArgumentException>();
    }

    [Test]
    public async Task MachineCodeRuleRequiresMatchingDeviceMetadata()
    {
        const string deviceId = "device-id-123";
        var rule = new LicenseMachineCodeRule(deviceId);
        var criteria = new LicenseCriteria();
        criteria.MetaData.Add(
            MachineCodeGenerator.MetadataKey,
            MachineCodeGenerator.Generate(deviceId));

        await rule.ValidateAsync(criteria);

        var mismatchedCriteria = new LicenseCriteria();
        mismatchedCriteria.MetaData.Add(
            MachineCodeGenerator.MetadataKey,
            MachineCodeGenerator.Generate("another-device"));
        await Assert.That(async () => await rule.ValidateAsync(mismatchedCriteria))
            .ThrowsExactly<LicenseViolationException>();
        await Assert.That(async () => await rule.ValidateAsync(new LicenseCriteria()))
            .ThrowsExactly<LicenseViolationException>();

        var missingMetadataCriteria = new LicenseCriteria { MetaData = null! };
        await Assert.That(async () => await rule.ValidateAsync(missingMetadataCriteria))
            .ThrowsExactly<LicenseViolationException>();
    }

    [Test]
    public async Task LibraryAssemblyHasTheExpectedStrongNameIdentity()
    {
        var token = typeof(License).Assembly.GetName().GetPublicKeyToken();
        var tokenText = token is null ? string.Empty : Convert.ToHexString(token).ToLowerInvariant();

        await Assert.That(tokenText).IsEqualTo("fa3d388d24e09245");
    }

    [Test]
    public async Task LicenseLoadPreservesStreamOwnershipAndEnforcesSizeLimit()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("<License/>"));

        var license = License.Load(stream, 32);

        await Assert.That(license.Document.Root!.Name.LocalName).IsEqualTo("License");
        await Assert.That(stream.CanRead).IsTrue();

        using var oversizedStream = new MemoryStream(Encoding.UTF8.GetBytes("<License/>"));
        await Assert.That(() => License.Load(oversizedStream, 5)).ThrowsExactly<XmlException>();
    }

    [Test]
    public async Task LicenseLoadRejectsDtd()
    {
        const string xml = "<!DOCTYPE License [<!ENTITY x \"value\">]><License>&x;</License>";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));

        await Assert.That(() => License.Load(stream)).ThrowsExactly<XmlException>();
    }

    [Test]
    public async Task LicenseLoadPreservesSignedXml()
    {
        using var privateKey = RSA.Create();
        using var publicKey = CreatePublicKey(privateKey);
        var license = new LicenseGenerator().Generate(
            privateKey,
            CreateCriteria(DateTimeOffset.UtcNow.AddDays(1)));
        using var stream = new MemoryStream();
        license.Document.Save(stream, SaveOptions.DisableFormatting);
        stream.Position = 0;

        var loadedLicense = License.Load(stream);
        var criteria = await new LicenseValidator().ValidateAsync(loadedLicense, publicKey, []);

        await Assert.That(criteria.Id).IsEqualTo(
            new LicenseCriteriaSerializer().Deserialize(license.Document).Id);
    }

    [Test]
    public async Task OfflineLeaseRuleEnforcesSevenDayLifetime()
    {
        var now = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(now);
        var criteria = new LicenseCriteria
        {
            IssueDate = now.AddDays(-1),
            ExpirationDate = now.AddDays(6)
        };

        await new LicenseOfflineLeaseRule(timeProvider).ValidateAsync(criteria);
        await Assert.That(criteria.ExpirationDate - criteria.IssueDate).IsEqualTo(TimeSpan.FromDays(7));
    }

    [Test]
    [Arguments("too-long")]
    [Arguments("future-issue")]
    public async Task OfflineLeaseRuleRejectsInvalidLease(string invalidLease)
    {
        var now = DateTimeOffset.UtcNow;
        var criteria = invalidLease switch
        {
            "too-long" => new LicenseCriteria
            {
                IssueDate = now.AddDays(-1),
                ExpirationDate = now.AddDays(7)
            },
            "future-issue" => new LicenseCriteria
            {
                IssueDate = now.AddMinutes(6),
                ExpirationDate = now.AddDays(1)
            },
            _ => throw new ArgumentOutOfRangeException(nameof(invalidLease))
        };

        await Assert.That(async () => await new LicenseOfflineLeaseRule().ValidateAsync(criteria))
            .ThrowsExactly<LicenseViolationException>();
    }

    [Test]
    public async Task RevocationRuleRejectsIdsFromItsSnapshot()
    {
        var revokedId = Guid.NewGuid();
        var snapshot = new HashSet<Guid> { revokedId };
        var rule = new LicenseRevocationRule(snapshot);
        snapshot.Clear();

        await Assert.That(async () => await rule.ValidateAsync(new LicenseCriteria { Id = revokedId }))
            .ThrowsExactly<LicenseViolationException>();
    }

    [Test]
    public async Task HttpLicenseSystemClockRuleReadsHttpsDateHeaderAndRejectsDrift()
    {
        var criteria = new LicenseCriteria();
        var serverTime = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        using var client = new HttpClient(new DateHeaderHandler(serverTime));

        var withinSkewRule = new HttpLicenseSystemClockRule(
            client,
            new Uri("https://time.example"),
            TimeSpan.FromMinutes(5),
            new FixedTimeProvider(serverTime.AddMinutes(5)));
        await withinSkewRule.ValidateAsync(criteria);

        var driftedRule = new HttpLicenseSystemClockRule(
            client,
            new Uri("https://time.example"),
            TimeSpan.FromMinutes(5),
            new FixedTimeProvider(serverTime.AddMinutes(5).AddSeconds(1)));

        await Assert.That(async () => await driftedRule.ValidateAsync(criteria))
            .ThrowsExactly<LicenseViolationException>();
    }

    [Test]
    public async Task HttpLicenseSystemClockRuleRejectsMissingDateAndCrossAuthorityRedirects()
    {
        var criteria = new LicenseCriteria();
        using var missingDateClient = new HttpClient(new DateHeaderHandler(null));
        var missingDateRule = new HttpLicenseSystemClockRule(missingDateClient, new Uri("https://time.example"));
        await Assert.That(async () => await missingDateRule.ValidateAsync(criteria))
            .ThrowsExactly<InvalidOperationException>();

        using var redirectClient = new HttpClient(new DateHeaderHandler(
            DateTimeOffset.UtcNow, new Uri("https://other.example")));
        var redirectRule = new HttpLicenseSystemClockRule(redirectClient, new Uri("https://time.example"));
        await Assert.That(async () => await redirectRule.ValidateAsync(criteria))
            .ThrowsExactly<InvalidOperationException>();

        using var redirectResponseClient = new HttpClient(new RedirectResponseHandler());
        var redirectResponseRule = new HttpLicenseSystemClockRule(
            redirectResponseClient,
            new Uri("https://time.example"));
        await Assert.That(async () => await redirectResponseRule.ValidateAsync(criteria))
            .ThrowsExactly<InvalidOperationException>();
    }

    [Test]
    public async Task HttpLicenseSystemClockRuleRequiresHttps()
    {
        using var httpClient = new HttpClient(new DateHeaderHandler(DateTimeOffset.UtcNow));

        await Assert.That(() => new HttpLicenseSystemClockRule(
            httpClient, new Uri("http://time.example")))
            .ThrowsExactly<ArgumentException>();
    }

    [Test]
    public async Task LicenseHttpClientDoesNotFollowRedirects()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var cancellationSource = new CancellationTokenSource();
        var requestCount = 0;

        var serverTask = Task.Run(async () =>
        {
            try
            {
                for (var requestNumber = 0; requestNumber < 2; requestNumber++)
                {
                    using var tcpClient = await listener.AcceptTcpClientAsync(cancellationSource.Token);
                    var stream = tcpClient.GetStream();
                    using var reader = new StreamReader(
                        stream,
                        Encoding.ASCII,
                        detectEncodingFromByteOrderMarks: false,
                        bufferSize: 1024,
                        leaveOpen: true);
                    string? line;
                    do
                    {
                        line = await reader.ReadLineAsync(cancellationSource.Token);
                    } while (!string.IsNullOrEmpty(line));

                    Interlocked.Increment(ref requestCount);
                    var location = requestNumber == 0
                        ? $"Location: http://localhost:{port}/redirected\r\n"
                        : string.Empty;
                    var status = requestNumber == 0 ? "302 Found" : "200 OK";
                    var response = Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 {status}\r\n{location}Content-Length: 0\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(response, cancellationSource.Token);
                }
            }
            catch (OperationCanceledException) when (cancellationSource.IsCancellationRequested)
            {
            }
            catch (SocketException) when (cancellationSource.IsCancellationRequested)
            {
            }
        });

        try
        {
            using var httpClient = LicenseHttpClient.Create();
            using var response = await httpClient.GetAsync(
                $"http://127.0.0.1:{port}/start",
                cancellationSource.Token);
            await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
            await Assert.That(requestCount).IsEqualTo(1);
        }
        finally
        {
            cancellationSource.Cancel();
            listener.Stop();
            await serverTask;
        }
    }

    [Test]
    public async Task SystemClockRuleAcceptsTrustedTimeAndRejectsLargeClockDrift()
    {
        var trustedNow = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        var criteria = new LicenseCriteria();
        await new LicenseSystemClockRule(
            trustedNow,
            TimeSpan.FromMinutes(5),
            new FixedTimeProvider(trustedNow)).ValidateAsync(criteria);

        await Assert.That(async () => await new LicenseSystemClockRule(
                trustedNow.AddMinutes(-10),
                TimeSpan.FromMinutes(5),
                new FixedTimeProvider(trustedNow)).ValidateAsync(criteria))
            .ThrowsExactly<LicenseViolationException>();
    }

    [Test]
    public async Task SimpleExpirationRuleUsesTimeProvider()
    {
        var now = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        var criteria = new LicenseCriteria { ExpirationDate = now };

        await new SimpleLicenseHasNotExpiredRule(new FixedTimeProvider(now)).ValidateAsync(criteria);

        await Assert.That(async () => await new SimpleLicenseHasNotExpiredRule(
                new FixedTimeProvider(now.AddTicks(1))).ValidateAsync(criteria))
            .ThrowsExactly<LicenseExpiredException>();
    }

    [Test]
    public async Task GeneratedLicenseRoundTripsAndRunsRules()
    {
        using var privateKey = RSA.Create();
        using var publicKey = CreatePublicKey(privateKey);
        var expected = CreateCriteria(DateTimeOffset.UtcNow.AddDays(1));
        var license = new LicenseGenerator().Generate(privateKey, expected);

        var metadataRule = new MetadataRule();
        var actual = await new LicenseValidator().ValidateAsync(
            license, publicKey, [new SimpleLicenseHasNotExpiredRule(), metadataRule]);

        await Assert.That(actual.Id).IsEqualTo(expected.Id);
        await Assert.That(actual.Type).IsEqualTo(expected.Type);
        await Assert.That(actual.MetaData["LicensedCores"]).IsEqualTo(expected.MetaData["LicensedCores"]);
        await Assert.That(actual.MetaData["Signature"]).IsEqualTo(expected.MetaData["Signature"]);
        await Assert.That(metadataRule.WasCalled).IsTrue();
    }

    [Test]
    public async Task ValidatesAgainstRetiringKeyDuringRotation()
    {
        using var retiringPrivateKey = RSA.Create();
        using var retiringPublicKey = CreatePublicKey(retiringPrivateKey);
        using var currentPublicKey = RSA.Create();
        var criteria = CreateCriteria(DateTimeOffset.UtcNow.AddDays(1));
        var license = new LicenseGenerator().Generate(retiringPrivateKey, criteria);

        var actual = await new LicenseValidator().ValidateWithAnyPublicKeyAsync(
            license, [currentPublicKey, retiringPublicKey], []);

        await Assert.That(actual.Id).IsEqualTo(criteria.Id);
    }

    [Test]
    public async Task RejectsLicenseWhenNoRotationKeyMatches()
    {
        using var signingKey = RSA.Create();
        using var unrelatedKey = RSA.Create();
        var license = new LicenseGenerator().Generate(
            signingKey,
            CreateCriteria(DateTimeOffset.UtcNow.AddDays(1)));

        await Assert.That(async () => await new LicenseValidator().ValidateWithAnyPublicKeyAsync(
            license, [unrelatedKey], [])).ThrowsExactly<InvalidLicenseException>();
    }

    [Test]
    public async Task GeneratedLicenseCanBeVerifiedIndependentlyAsXmlDsig()
    {
        using var privateKey = RSA.Create();
        var publicKeyPem = privateKey.ExportSubjectPublicKeyInfoPem();
        var license = new LicenseGenerator().Generate(privateKey, CreateCriteria(DateTimeOffset.UtcNow.AddDays(1)));
        var xmlDocument = new XmlDocument { PreserveWhitespace = true };
        xmlDocument.LoadXml(license.Document.ToString(SaveOptions.DisableFormatting));
        var signature = (XmlElement)xmlDocument.GetElementsByTagName(
            "Signature", SignedXml.XmlDsigNamespaceUrl)[0]!;
        var signedXml = new SignedXml(xmlDocument);
        signedXml.LoadXml(signature);

        using var rsa = RSA.Create();
        rsa.ImportFromPem(publicKeyPem);

        await Assert.That(signedXml.CheckSignature(rsa)).IsTrue();
    }

    [Test]
    public async Task RejectsTamperingAndWrongKeyWithoutChangingDocument()
    {
        using var privateKey = RSA.Create();
        using var publicKey = CreatePublicKey(privateKey);
        using var wrongKey = RSA.Create();
        var license = new LicenseGenerator().Generate(privateKey, CreateCriteria(DateTimeOffset.UtcNow.AddDays(1)));
        var original = license.Document.ToString(SaveOptions.DisableFormatting);

        await Assert.That(new DocumentSigning().Validate(license.Document, wrongKey)).IsFalse();
        await Assert.That(license.Document.ToString(SaveOptions.DisableFormatting)).IsEqualTo(original);

        license.Document.Root!.Element("Type")!.Value = "Tampered";
        var tampered = license.Document.ToString(SaveOptions.DisableFormatting);
        await Assert.That(new DocumentSigning().Validate(license.Document, publicKey)).IsFalse();
        await Assert.That(license.Document.ToString(SaveOptions.DisableFormatting)).IsEqualTo(tampered);
    }

    [Test]
    public async Task ReportsExpiredLicenseAsRuleViolation()
    {
        using var key = RSA.Create();
        using var publicKey = CreatePublicKey(key);
        var license = new LicenseGenerator().Generate(key, CreateCriteria(DateTimeOffset.UtcNow.AddDays(-1)));

        var exception = await Assert.That(async () => await new LicenseValidator().ValidateAsync(
            license, publicKey, [new SimpleLicenseHasNotExpiredRule()]))
            .ThrowsExactly<AggregateException>();

        await Assert.That(exception!.InnerExceptions.Count).IsEqualTo(1);
        await Assert.That(exception.InnerExceptions[0] is LicenseExpiredException).IsTrue();
    }

    [Test]
    [Arguments("unsupported-algorithm")]
    [Arguments("unsupported-transform")]
    [Arguments("missing-signature-value")]
    [Arguments("invalid-signature-value")]
    [Arguments("external-reference")]
    [Arguments("multiple-signatures")]
    public async Task MalformedSignaturesAreRejectedWithoutChangingDocument(string malformed)
    {
        using var key = RSA.Create();
        using var publicKey = CreatePublicKey(key);
        var license = new LicenseGenerator().Generate(key, CreateCriteria(DateTimeOffset.UtcNow.AddDays(1)));
        XNamespace signatureNamespace = SignedXml.XmlDsigNamespaceUrl;
        var signature = license.Document.Root!.Element(signatureNamespace + "Signature")!;
        switch (malformed)
        {
            case "unsupported-algorithm":
                signature.Element(signatureNamespace + "SignedInfo")!
                    .Element(signatureNamespace + "SignatureMethod")!
                    .SetAttributeValue("Algorithm", SignedXml.XmlDsigRSASHA1Url);
                break;
            case "unsupported-transform":
                signature.Element(signatureNamespace + "SignedInfo")!
                    .Element(signatureNamespace + "Reference")!
                    .Element(signatureNamespace + "Transforms")!
                    .Elements(signatureNamespace + "Transform")
                    .First()
                    .SetAttributeValue("Algorithm", SignedXml.XmlDsigXsltTransformUrl);
                break;
            case "missing-signature-value":
                signature.Element(signatureNamespace + "SignatureValue")!.Remove();
                break;
            case "invalid-signature-value":
                signature.Element(signatureNamespace + "SignatureValue")!.Value = "not base64";
                break;
            case "external-reference":
                signature.Element(signatureNamespace + "SignedInfo")!
                    .Element(signatureNamespace + "Reference")!
                    .SetAttributeValue("URI", "https://example.invalid/license");
                break;
            case "multiple-signatures":
                license.Document.Root!.Add(new XElement(signature));
                break;
        }
        var before = license.Document.ToString(SaveOptions.DisableFormatting);

        await Assert.That(async () => await new LicenseValidator().ValidateAsync(
            license, publicKey, [])).ThrowsExactly<InvalidLicenseException>();
        await Assert.That(license.Document.ToString(SaveOptions.DisableFormatting)).IsEqualTo(before);
    }

    [Test]
    public async Task EmptyDocumentIsRejected()
    {
        using var publicKey = RSA.Create();

        await Assert.That(new DocumentSigning().Validate(new XDocument(), publicKey)).IsFalse();
    }

    [Test]
    public async Task CannotSignDocumentWithoutRoot()
    {
        using var key = RSA.Create();

        await Assert.That(() => new DocumentSigning().Sign(new XDocument(), key))
            .ThrowsExactly<InvalidOperationException>();
    }

    [Test]
    public async Task LicenseLoadAsyncPreservesStreamOwnershipAndEnforcesSizeLimit()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("<License/>"));

        var license = await License.LoadAsync(stream, 32);

        await Assert.That(license.Document.Root!.Name.LocalName).IsEqualTo("License");
        await Assert.That(stream.CanRead).IsTrue();

        using var oversizedStream = new MemoryStream(Encoding.UTF8.GetBytes("<License/>"));
        await Assert.That(async () => await License.LoadAsync(oversizedStream, 5))
            .ThrowsExactly<XmlException>();
    }

    [Test]
    public async Task LicenseLoadAsyncRejectsDtd()
    {
        const string xml = "<!DOCTYPE License [<!ENTITY x \"value\">]><License>&x;</License>";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));

        await Assert.That(async () => await License.LoadAsync(stream))
            .ThrowsExactly<XmlException>();
    }

    [Test]
    public async Task LicenseSaveAndLoadStreamRoundTripsSignedXml()
    {
        using var privateKey = RSA.Create();
        using var publicKey = CreatePublicKey(privateKey);
        var license = new LicenseGenerator().Generate(
            privateKey,
            CreateCriteria(DateTimeOffset.UtcNow.AddDays(1)));

        using var syncStream = new MemoryStream();
        license.Save(syncStream);
        await Assert.That(syncStream.CanWrite).IsTrue();
        syncStream.Position = 0;

        var syncLoaded = License.Load(syncStream);
        await new LicenseValidator().ValidateAsync(syncLoaded, publicKey, []);

        using var asyncStream = new MemoryStream();
        await license.SaveAsync(asyncStream);
        await Assert.That(asyncStream.CanWrite).IsTrue();
        asyncStream.Position = 0;

        var asyncLoaded = await License.LoadAsync(asyncStream);
        var criteria = await new LicenseValidator().ValidateAsync(asyncLoaded, publicKey, []);

        await Assert.That(criteria.Id).IsEqualTo(
            new LicenseCriteriaSerializer().Deserialize(license.Document).Id);
    }

    [Test]
    public async Task LicenseSaveAndLoadFileRoundTripsSignedXml()
    {
        using var privateKey = RSA.Create();
        using var publicKey = CreatePublicKey(privateKey);
        var license = new LicenseGenerator().Generate(
            privateKey,
            CreateCriteria(DateTimeOffset.UtcNow.AddDays(1)));
        var expectedId = new LicenseCriteriaSerializer().Deserialize(license.Document).Id;

        var tempDir = Path.Combine(Path.GetTempPath(), $"kinda-licensing-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var syncPath = Path.Combine(tempDir, "sync-license.xml");
            license.Save(syncPath);
            var syncLoaded = License.Load(syncPath);
            var syncCriteria = await new LicenseValidator().ValidateAsync(syncLoaded, publicKey, []);
            await Assert.That(syncCriteria.Id).IsEqualTo(expectedId);

            var asyncPath = Path.Combine(tempDir, "async-license.xml");
            await license.SaveAsync(asyncPath);
            var asyncLoaded = await License.LoadAsync(asyncPath);
            var asyncCriteria = await new LicenseValidator().ValidateAsync(asyncLoaded, publicKey, []);
            await Assert.That(asyncCriteria.Id).IsEqualTo(expectedId);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public async Task ValidateAsyncRunsSyncAndAsyncRules()
    {
        using var privateKey = RSA.Create();
        using var publicKey = CreatePublicKey(privateKey);
        var expected = CreateCriteria(DateTimeOffset.UtcNow.AddDays(1));
        var license = new LicenseGenerator().Generate(privateKey, expected);

        var syncRule = new MetadataRule();
        var asyncRule = new AsyncMetadataRule();
        var actual = await new LicenseValidator().ValidateAsync(
            license,
            publicKey,
            [new SimpleLicenseHasNotExpiredRule(), syncRule, asyncRule]);

        await Assert.That(actual.Id).IsEqualTo(expected.Id);
        await Assert.That(syncRule.WasCalled).IsTrue();
        await Assert.That(asyncRule.WasCalled).IsTrue();
    }

    [Test]
    public async Task ValidateAsyncAggregatesRuleFailures()
    {
        using var privateKey = RSA.Create();
        using var publicKey = CreatePublicKey(privateKey);
        var license = new LicenseGenerator().Generate(
            privateKey,
            CreateCriteria(DateTimeOffset.UtcNow.AddDays(-1)));

        var exception = await Assert.That(async () => await new LicenseValidator().ValidateAsync(
            license,
            publicKey,
            [new SimpleLicenseHasNotExpiredRule(), new AsyncFailingRule()]))
            .ThrowsExactly<AggregateException>();

        await Assert.That(exception!.InnerExceptions.Count).IsEqualTo(2);
        await Assert.That(exception.InnerExceptions[0] is LicenseExpiredException).IsTrue();
        await Assert.That(exception.InnerExceptions[1] is LicenseViolationException).IsTrue();
    }

    [Test]
    public async Task ValidateWithAnyPublicKeyAsyncSupportsKeyRotationAndRejectsUnknownKeys()
    {
        using var retiringPrivateKey = RSA.Create();
        using var retiringPublicKey = CreatePublicKey(retiringPrivateKey);
        using var currentPublicKey = RSA.Create();
        using var unrelatedKey = RSA.Create();
        var criteria = CreateCriteria(DateTimeOffset.UtcNow.AddDays(1));
        var license = new LicenseGenerator().Generate(retiringPrivateKey, criteria);

        var asyncRule = new AsyncMetadataRule();
        var actual = await new LicenseValidator().ValidateWithAnyPublicKeyAsync(
            license,
            [currentPublicKey, retiringPublicKey],
            [asyncRule]);

        await Assert.That(actual.Id).IsEqualTo(criteria.Id);
        await Assert.That(asyncRule.WasCalled).IsTrue();

        await Assert.That(async () => await new LicenseValidator().ValidateWithAnyPublicKeyAsync(
            license,
            [unrelatedKey],
            [new AsyncMetadataRule()]))
            .ThrowsExactly<InvalidLicenseException>();
    }

    [Test]
    public async Task ValidateAsyncPropagatesCancellation()
    {
        using var privateKey = RSA.Create();
        using var publicKey = CreatePublicKey(privateKey);
        var license = new LicenseGenerator().Generate(
            privateKey,
            CreateCriteria(DateTimeOffset.UtcNow.AddDays(1)));

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.That(async () => await new LicenseValidator().ValidateAsync(
            license,
            publicKey,
            [new AsyncMetadataRule()],
            cts.Token))
            .Throws<OperationCanceledException>();

        using var inRuleCts = new CancellationTokenSource();
        await Assert.That(async () => await new LicenseValidator().ValidateAsync(
            license,
            publicKey,
            [new AsyncCancelingRule(inRuleCts)],
            inRuleCts.Token))
            .Throws<OperationCanceledException>();

        using var nonThrowingCts = new CancellationTokenSource();
        await Assert.That(async () => await new LicenseValidator().ValidateAsync(
            license,
            publicKey,
            [new AsyncNonThrowingCancelRule(nonThrowingCts)],
            nonThrowingCts.Token))
            .Throws<OperationCanceledException>();
    }

    [Test]
    public async Task LicenseParseAndToXmlStringRoundTripsSignedXmlAndEnforcesLimits()
    {
        using var privateKey = RSA.Create();
        using var publicKey = CreatePublicKey(privateKey);
        var license = new LicenseGenerator().Generate(
            privateKey,
            CreateCriteria(DateTimeOffset.UtcNow.AddDays(1)));

        var xml = license.ToXmlString();
        var parsed = License.Parse(xml);
        var criteria = await new LicenseValidator().ValidateAsync(parsed, publicKey, []);

        await Assert.That(criteria.Id).IsEqualTo(
            new LicenseCriteriaSerializer().Deserialize(license.Document).Id);

        await Assert.That(() => License.Parse("<License/>", 5)).ThrowsExactly<XmlException>();
        await Assert.That(() => License.Parse("<!DOCTYPE License [<!ENTITY x \"value\">]><License>&x;</License>"))
            .ThrowsExactly<XmlException>();
    }

    [Test]
    public async Task HttpLicenseRevocationRuleChecksRemoteRevocationList()
    {
        var revokedId = Guid.NewGuid();
        var activeId = Guid.NewGuid();
        var json = $"[\"{revokedId:D}\"]";
        using var client = new HttpClient(new JsonHandler(json));
        var rule = new HttpLicenseRevocationRule(client, new Uri("https://revocation.example/list.json"));

        await rule.ValidateAsync(new LicenseCriteria { Id = activeId });

        await Assert.That(async () => await rule.ValidateAsync(new LicenseCriteria { Id = revokedId }))
            .ThrowsExactly<LicenseViolationException>();

        using var oversizedClient = new HttpClient(new HttpContentHandler(new OversizedJsonContent()));
        var oversizedRule = new HttpLicenseRevocationRule(
            oversizedClient,
            new Uri("https://revocation.example/list.json"));
        await Assert.That(async () => await oversizedRule.ValidateAsync(new LicenseCriteria { Id = activeId }))
            .Throws<HttpRequestException>();

        using var smallerLimitClient = new HttpClient(new JsonHandler("[]"));
        var smallerLimitRule = new HttpLicenseRevocationRule(
            smallerLimitClient,
            new Uri("https://revocation.example/list.json"),
            maximumResponseBytes: 1);
        await Assert.That(async () => await smallerLimitRule.ValidateAsync(new LicenseCriteria { Id = activeId }))
            .Throws<HttpRequestException>();

        await Assert.That(() => new HttpLicenseRevocationRule(
            client,
            new Uri("https://revocation.example/list.json"),
            maximumResponseBytes: 0))
            .ThrowsExactly<ArgumentOutOfRangeException>();

        await Assert.That(() => new HttpLicenseRevocationRule(
            client, new Uri("http://revocation.example/list.json")))
            .ThrowsExactly<ArgumentException>();

        using var redirectClient = new HttpClient(new JsonHandler(json, new Uri("https://other.example/list.json")));
        var redirectRule = new HttpLicenseRevocationRule(redirectClient, new Uri("https://revocation.example/list.json"));
        await Assert.That(async () => await redirectRule.ValidateAsync(new LicenseCriteria { Id = activeId }))
            .ThrowsExactly<InvalidOperationException>();

        using var redirectResponseClient = new HttpClient(new RedirectResponseHandler());
        var redirectResponseRule = new HttpLicenseRevocationRule(
            redirectResponseClient,
            new Uri("https://revocation.example/list.json"));
        await Assert.That(async () => await redirectResponseRule.ValidateAsync(new LicenseCriteria { Id = activeId }))
            .ThrowsExactly<InvalidOperationException>();
    }

    [Test]
    public async Task LicenseTypeRuleAllowsMatchingTypesAndRejectsOthers()
    {
        var rule = new LicenseTypeRule(["Subscription", "Enterprise"]);
        await rule.ValidateAsync(new LicenseCriteria { Type = "Subscription" });

        await Assert.That(async () => await rule.ValidateAsync(new LicenseCriteria { Type = "Trial" }))
            .ThrowsExactly<LicenseViolationException>();

        var caseInsensitiveRule = new LicenseTypeRule(["pro"], StringComparer.OrdinalIgnoreCase);
        await caseInsensitiveRule.ValidateAsync(new LicenseCriteria { Type = "PRO" });

        await Assert.That(() => new LicenseTypeRule([])).ThrowsExactly<ArgumentException>();
    }

    private static LicenseCriteria CreateCriteria(DateTimeOffset expiration) => new()
    {
        Id = Guid.NewGuid(),
        IssueDate = DateTimeOffset.UtcNow,
        ExpirationDate = expiration,
        Type = "Subscription",
        MetaData = new Dictionary<string, string>
        {
            ["LicensedCores"] = "2",
            ["Signature"] = "metadata value"
        }
    };

    private static RSA CreatePublicKey(RSA privateKey)
    {
        var publicKey = RSA.Create();
        publicKey.ImportFromPem(privateKey.ExportSubjectPublicKeyInfoPem());
        return publicKey;
    }

    private sealed class DateHeaderHandler : HttpMessageHandler
    {
        private readonly DateTimeOffset? _date;
        private readonly Uri? _responseUri;

        public DateHeaderHandler(DateTimeOffset? date, Uri? responseUri = null)
        {
            _date = date;
            _responseUri = responseUri;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (_responseUri is not null)
                request.RequestUri = _responseUri;

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request
            };
            if (_date is not null)
                response.Headers.Date = _date;

            return Task.FromResult(response);
        }
    }

    private sealed class MetadataRule : ILicenseValidationRule
    {
        public bool WasCalled { get; private set; }

        public ValueTask ValidateAsync(LicenseCriteria licenseCriteria, CancellationToken cancellationToken = default)
        {
            WasCalled = true;
            if (licenseCriteria.MetaData["LicensedCores"] != "2")
                throw new LicenseViolationException("Invalid licensed core count.");
            return ValueTask.CompletedTask;
        }
    }

    private sealed class AsyncMetadataRule : ILicenseValidationRule
    {
        public bool WasCalled { get; private set; }

        public async ValueTask ValidateAsync(
            LicenseCriteria licenseCriteria,
            CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            WasCalled = true;
            if (licenseCriteria.MetaData["LicensedCores"] != "2")
                throw new LicenseViolationException("Invalid licensed core count.");
        }
    }

    private sealed class AsyncFailingRule : ILicenseValidationRule
    {
        public async ValueTask ValidateAsync(
            LicenseCriteria licenseCriteria,
            CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            throw new LicenseViolationException("Async validation failed.");
        }
    }

    private sealed class AsyncCancelingRule(CancellationTokenSource cts) : ILicenseValidationRule
    {
        public async ValueTask ValidateAsync(
            LicenseCriteria licenseCriteria,
            CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            cts.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private sealed class AsyncNonThrowingCancelRule(CancellationTokenSource cts) : ILicenseValidationRule
    {
        public ValueTask ValidateAsync(
            LicenseCriteria licenseCriteria,
            CancellationToken cancellationToken = default)
        {
            cts.Cancel();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class JsonHandler(string json, Uri? responseUri = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (responseUri is not null)
                request.RequestUri = responseUri;

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class HttpContentHandler(HttpContent content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = content
            });
    }

    private sealed class OversizedJsonContent : HttpContent
    {
        private readonly byte[] _content = Encoding.UTF8.GetBytes(new string(' ', 1_048_577));

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(_content, 0, _content.Length);

        protected override Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken) =>
            stream.WriteAsync(_content, 0, _content.Length, cancellationToken);
    }

    private sealed class RedirectResponseHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                RequestMessage = request,
                Headers = { Location = new Uri("https://other.example/redirected") }
            });
    }
}
