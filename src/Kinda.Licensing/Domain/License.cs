using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace Kinda.Licensing;

/// <summary>Represents a signed XML license document.</summary>
public sealed class License
{
    private const long DefaultMaximumCharactersInDocument = 1_000_000;

    /// <summary>Initializes a license with its XML document.</summary>
    /// <param name="document">The license XML document.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    public License(XDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        Document = document;
    }

    /// <summary>Gets the underlying XML document.</summary>
    /// <remarks>The document is mutable; changing signed content invalidates its signature.</remarks>
    public XDocument Document { get; }

    /// <summary>Loads a license from an XML stream with a one-million-character document limit.</summary>
    /// <param name="stream">The stream containing the license XML. The stream remains open.</param>
    /// <returns>The loaded license.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.</exception>
    /// <exception cref="XmlException">The XML is invalid, contains a DTD, or exceeds the document size limit.</exception>
    /// <exception cref="IOException">An I/O error occurs while reading the stream.</exception>
    public static License Load(Stream stream) => Load(stream, DefaultMaximumCharactersInDocument);

    /// <summary>Loads a license from an XML stream with a caller-specified character limit.</summary>
    /// <param name="stream">The stream containing the license XML. The stream remains open.</param>
    /// <param name="maxCharactersInDocument">The maximum number of XML characters to read; must be positive.</param>
    /// <returns>The loaded license.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxCharactersInDocument"/> is not positive.</exception>
    /// <exception cref="XmlException">The XML is invalid, contains a DTD, or exceeds the document size limit.</exception>
    /// <exception cref="IOException">An I/O error occurs while reading the stream.</exception>
    public static License Load(Stream stream, long maxCharactersInDocument)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (maxCharactersInDocument <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxCharactersInDocument));

        var settings = CreateXmlReaderSettings(maxCharactersInDocument, async: false);
        using var reader = XmlReader.Create(stream, settings);
        return new License(XDocument.Load(reader, LoadOptions.PreserveWhitespace));
    }

    /// <summary>Loads a license from an XML file with a one-million-character document limit.</summary>
    /// <param name="path">The path to the license XML file.</param>
    /// <returns>The loaded license.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or whitespace.</exception>
    /// <exception cref="XmlException">The XML is invalid, contains a DTD, or exceeds the document size limit.</exception>
    /// <exception cref="IOException">An I/O error occurs while reading the file.</exception>
    public static License Load(string path) => Load(path, DefaultMaximumCharactersInDocument);

    /// <summary>Loads a license from an XML file with a caller-specified character limit.</summary>
    /// <param name="path">The path to the license XML file.</param>
    /// <param name="maxCharactersInDocument">The maximum number of XML characters to read; must be positive.</param>
    /// <returns>The loaded license.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxCharactersInDocument"/> is not positive.</exception>
    /// <exception cref="XmlException">The XML is invalid, contains a DTD, or exceeds the document size limit.</exception>
    /// <exception cref="IOException">An I/O error occurs while reading the file.</exception>
    public static License Load(string path, long maxCharactersInDocument)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (maxCharactersInDocument <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxCharactersInDocument));

        using var stream = File.OpenRead(path);
        return Load(stream, maxCharactersInDocument);
    }

    /// <summary>Asynchronously loads a license from an XML stream with a one-million-character document limit.</summary>
    /// <param name="stream">The stream containing the license XML. The stream remains open.</param>
    /// <param name="cancellationToken">A token that can cancel the read operation.</param>
    /// <returns>The loaded license.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.</exception>
    /// <exception cref="XmlException">The XML is invalid, contains a DTD, or exceeds the document size limit.</exception>
    /// <exception cref="IOException">An I/O error occurs while reading the stream.</exception>
    /// <exception cref="OperationCanceledException">The operation is canceled.</exception>
    public static Task<License> LoadAsync(Stream stream, CancellationToken cancellationToken = default) =>
        LoadAsync(stream, DefaultMaximumCharactersInDocument, cancellationToken);

    /// <summary>Asynchronously loads a license from an XML stream with a caller-specified character limit.</summary>
    /// <param name="stream">The stream containing the license XML. The stream remains open.</param>
    /// <param name="maxCharactersInDocument">The maximum number of XML characters to read; must be positive.</param>
    /// <param name="cancellationToken">A token that can cancel the read operation.</param>
    /// <returns>The loaded license.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxCharactersInDocument"/> is not positive.</exception>
    /// <exception cref="XmlException">The XML is invalid, contains a DTD, or exceeds the document size limit.</exception>
    /// <exception cref="IOException">An I/O error occurs while reading the stream.</exception>
    /// <exception cref="OperationCanceledException">The operation is canceled.</exception>
    public static async Task<License> LoadAsync(
        Stream stream,
        long maxCharactersInDocument,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (maxCharactersInDocument <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxCharactersInDocument));

        var settings = CreateXmlReaderSettings(maxCharactersInDocument, async: true);
        using var reader = XmlReader.Create(stream, settings);
        var document = await XDocument.LoadAsync(reader, LoadOptions.PreserveWhitespace, cancellationToken)
            .ConfigureAwait(false);
        return new License(document);
    }

    /// <summary>Asynchronously loads a license from an XML file with a one-million-character document limit.</summary>
    /// <param name="path">The path to the license XML file.</param>
    /// <param name="cancellationToken">A token that can cancel the read operation.</param>
    /// <returns>The loaded license.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or whitespace.</exception>
    /// <exception cref="XmlException">The XML is invalid, contains a DTD, or exceeds the document size limit.</exception>
    /// <exception cref="IOException">An I/O error occurs while reading the file.</exception>
    /// <exception cref="OperationCanceledException">The operation is canceled.</exception>
    public static Task<License> LoadAsync(string path, CancellationToken cancellationToken = default) =>
        LoadAsync(path, DefaultMaximumCharactersInDocument, cancellationToken);

    /// <summary>Asynchronously loads a license from an XML file with a caller-specified character limit.</summary>
    /// <param name="path">The path to the license XML file.</param>
    /// <param name="maxCharactersInDocument">The maximum number of XML characters to read; must be positive.</param>
    /// <param name="cancellationToken">A token that can cancel the read operation.</param>
    /// <returns>The loaded license.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxCharactersInDocument"/> is not positive.</exception>
    /// <exception cref="XmlException">The XML is invalid, contains a DTD, or exceeds the document size limit.</exception>
    /// <exception cref="IOException">An I/O error occurs while reading the file.</exception>
    /// <exception cref="OperationCanceledException">The operation is canceled.</exception>
    public static async Task<License> LoadAsync(
        string path,
        long maxCharactersInDocument,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (maxCharactersInDocument <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxCharactersInDocument));

        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: true);
        return await LoadAsync(stream, maxCharactersInDocument, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Saves the license XML to a stream without formatting so the XMLDSIG signature is preserved.</summary>
    /// <param name="stream">The destination stream. The stream remains open.</param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.</exception>
    /// <exception cref="IOException">An I/O error occurs while writing to the stream.</exception>
    public void Save(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        Document.Save(stream, SaveOptions.DisableFormatting);
    }

    /// <summary>Saves the license XML to a file without formatting so the XMLDSIG signature is preserved.</summary>
    /// <param name="path">The destination file path.</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or whitespace.</exception>
    /// <exception cref="IOException">An I/O error occurs while writing to the file.</exception>
    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        Save(stream);
    }

    /// <summary>Asynchronously saves the license XML to a stream without formatting so the XMLDSIG signature is preserved.</summary>
    /// <param name="stream">The destination stream. The stream remains open.</param>
    /// <param name="cancellationToken">A token that can cancel the write operation.</param>
    /// <returns>A task that represents the asynchronous save operation.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.</exception>
    /// <exception cref="IOException">An I/O error occurs while writing to the stream.</exception>
    /// <exception cref="OperationCanceledException">The operation is canceled.</exception>
    public Task SaveAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        return Document.SaveAsync(stream, SaveOptions.DisableFormatting, cancellationToken);
    }

    /// <summary>Asynchronously saves the license XML to a file without formatting so the XMLDSIG signature is preserved.</summary>
    /// <param name="path">The destination file path.</param>
    /// <param name="cancellationToken">A token that can cancel the write operation.</param>
    /// <returns>A task that represents the asynchronous save operation.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or whitespace.</exception>
    /// <exception cref="IOException">An I/O error occurs while writing to the file.</exception>
    /// <exception cref="OperationCanceledException">The operation is canceled.</exception>
    public async Task SaveAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        await using var stream = new FileStream(
            path,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            useAsync: true);
        await SaveAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Parses a license from an XML string with a one-million-character document limit.</summary>
    /// <param name="xml">The license XML string.</param>
    /// <returns>The parsed license.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="xml"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="xml"/> is empty or whitespace.</exception>
    /// <exception cref="XmlException">The XML is invalid, contains a DTD, or exceeds the document size limit.</exception>
    public static License Parse(string xml) => Parse(xml, DefaultMaximumCharactersInDocument);

    /// <summary>Parses a license from an XML string with a caller-specified character limit.</summary>
    /// <param name="xml">The license XML string.</param>
    /// <param name="maxCharactersInDocument">The maximum number of XML characters to read; must be positive.</param>
    /// <returns>The parsed license.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="xml"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="xml"/> is empty or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxCharactersInDocument"/> is not positive.</exception>
    /// <exception cref="XmlException">The XML is invalid, contains a DTD, or exceeds the document size limit.</exception>
    public static License Parse(string xml, long maxCharactersInDocument)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(xml);
        if (maxCharactersInDocument <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxCharactersInDocument));

        using var stringReader = new StringReader(xml);
        var settings = CreateXmlReaderSettings(maxCharactersInDocument, async: false);
        using var reader = XmlReader.Create(stringReader, settings);
        return new License(XDocument.Load(reader, LoadOptions.PreserveWhitespace));
    }

    /// <summary>Returns the license XML string without formatting so the XMLDSIG signature is preserved.</summary>
    /// <returns>The unformatted XML representation of the license.</returns>
    public string ToXmlString() => Document.ToString(SaveOptions.DisableFormatting);

    private static XmlReaderSettings CreateXmlReaderSettings(long maxCharactersInDocument, bool async) => new()
    {
        Async = async,
        CloseInput = false,
        DtdProcessing = DtdProcessing.Prohibit,
        MaxCharactersInDocument = maxCharactersInDocument,
        XmlResolver = null
    };
}
