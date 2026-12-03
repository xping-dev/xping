// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Xml;

namespace Xping.Evidence.Results;

/// <summary>
/// The one XML reader setup for result files (Spec 020 §4.1, §4.2), shared by the JUnit and TRX
/// importers.
/// </summary>
internal static class ResultXml
{
    /// <summary>
    /// The local name of the first element in a file's head, or <see langword="null"/> when the head
    /// isn't XML or ends before one. Only a BOM, the XML declaration, comments, processing
    /// instructions, a <c>DOCTYPE</c> and whitespace may come before it. Never throws.
    /// </summary>
    /// <param name="head">The first bytes of the file.</param>
    /// <returns>The root element's local name.</returns>
    public static string? RootElement(ReadOnlyMemory<byte> head)
    {
        if (head.IsEmpty)
            return null;

        try
        {
            using var stream = new MemoryStream(head.ToArray(), writable: false);
            using XmlReader reader = CreateReader(stream);
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element)
                    return reader.LocalName;
            }

            return null;
        }
        catch (XmlException)
        {
            // A head cut inside a comment, or bytes that aren't XML at all.
            return null;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>
    /// A streaming reader that never resolves anything: a <c>DOCTYPE</c> is skipped, no entity is
    /// expanded, and no file or URL is read. An undefined entity reference is then malformed XML.
    /// </summary>
    /// <param name="stream">The file's bytes. Left open.</param>
    /// <returns>The reader.</returns>
    public static XmlReader CreateReader(Stream stream) => XmlReader.Create(stream, new XmlReaderSettings
    {
        DtdProcessing = DtdProcessing.Ignore,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        CloseInput = false,
    });
}
