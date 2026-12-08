// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Xml;
using Xping.Core.Facts;

namespace Xping.Cli.Fingerprints;

/// <summary>Why a project keeps comment markers although an attribute was asked for or expected (Spec 042 §7.3).</summary>
internal enum AttributeUnavailableReason
{
    /// <summary>Files in scope with no project (§7.1).</summary>
    NoProject,

    /// <summary>An old-style project: it compiles only the files it lists.</summary>
    NotSdkStyle,

    /// <summary>The project turns off default compile items.</summary>
    NoDefaultCompileItems,

    /// <summary>The class file, or an <c>Xping.TestFingerprintAttribute</c> §7.2 didn't accept, already exists.</summary>
    TypeExists,

    /// <summary>The project declares more than one fingerprint attribute class (§7.2).</summary>
    Several,
}

/// <summary>
/// The attribute class <c>--attribute</c> adds (Spec 042 §7.3): its text and the checks that say a
/// project can compile it without other changes. <c>init</c> (Spec 043) adds it through this too.
/// </summary>
internal static class AttributeClassFile
{
    /// <summary>The class file's name, in the project directory.</summary>
    public const string FileName = "TestFingerprintAttribute.cs";

    /// <summary>The class the file declares, as <see cref="IFingerprintWriter.FindAttributeClasses"/> reports it.</summary>
    public static AttributeClass Class { get; } = new("Xping", "TestFingerprintAttribute", Accepted: true);

    // UTF-8 without BOM (§7.3).
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly string[] Lines =
    [
        "// Added by `xping fingerprint add --attribute`. Xping finds [TestFingerprint(\"…\")] by name,",
        "// so this class only has to compile; keep it, and don't make it [Conditional].",
        "namespace Xping",
        "{",
        "    [System.AttributeUsage(System.AttributeTargets.Method, AllowMultiple = false, Inherited = false)]",
        "    internal sealed class TestFingerprintAttribute : System.Attribute",
        "    {",
        "        public TestFingerprintAttribute(string value) { Value = value; }",
        string.Empty,
        "        public string Value { get; private set; }",
        "    }",
        "}",
    ];

    /// <summary>The class file's text, every line ended with <paramref name="lineEnd"/>.</summary>
    /// <param name="lineEnd">The line end: the <c>.csproj</c>'s (<see cref="LineEndOf"/>).</param>
    /// <returns>The text.</returns>
    public static string Text(string lineEnd)
    {
        ArgumentNullException.ThrowIfNull(lineEnd);
        StringBuilder text = new();
        foreach (string line in Lines)
            text.Append(line).Append(lineEnd);
        return text.ToString();
    }

    /// <summary>The class file's bytes: <see cref="Text"/> in UTF-8 without BOM.</summary>
    /// <param name="lineEnd">The line end.</param>
    /// <returns>The bytes.</returns>
    public static byte[] Bytes(string lineEnd) => Utf8.GetBytes(Text(lineEnd));

    /// <summary>A file's first line end (<c>\r\n</c>, <c>\n</c> or a lone <c>\r</c>); <c>\n</c> when it has none.</summary>
    /// <param name="bytes">The file's bytes.</param>
    /// <returns>The line end.</returns>
    public static string LineEndOf(ReadOnlySpan<byte> bytes)
    {
        // A UTF-16 CRLF is 0D 00 0A 00 (or 00 0D 00 0A), so its bytes don't sit side by side: decode
        // by the BOM first. Anything else is ASCII-compatible and read as bytes.
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
            return FirstLineEnd(Encoding.Unicode.GetString(bytes[2..]));
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
            return FirstLineEnd(Encoding.BigEndianUnicode.GetString(bytes[2..]));

        int index = bytes.IndexOfAny((byte)'\r', (byte)'\n');
        if (index < 0 || bytes[index] == (byte)'\n')
            return "\n";
        return index + 1 < bytes.Length && bytes[index + 1] == (byte)'\n' ? "\r\n" : "\r";
    }

    private static string FirstLineEnd(string text)
    {
        int index = text.AsSpan().IndexOfAny('\r', '\n');
        if (index < 0 || text[index] == '\n')
            return "\n";
        return index + 1 < text.Length && text[index + 1] == '\n' ? "\r\n" : "\r";
    }

    /// <summary>
    /// Why the project can't compile the class without other changes; null when it can. Checks the
    /// <c>.csproj</c> (read with DTD processing prohibited; <c>Directory.Build.props</c> is not read),
    /// then the types already there.
    /// </summary>
    /// <param name="projectFile">The <c>.csproj</c>, a full path.</param>
    /// <param name="typeDeclared">
    /// Whether a project file declares <c>Xping.TestFingerprintAttribute</c> or <c>Xping.TestFingerprint</c>
    /// that §7.2 didn't accept.
    /// </param>
    /// <returns>The reason, or null.</returns>
    public static AttributeUnavailableReason? Check(string projectFile, bool typeDeclared)
    {
        ArgumentNullException.ThrowIfNull(projectFile);
        (bool sdkStyle, bool defaultCompileItems) = ReadProject(projectFile);
        if (!sdkStyle)
            return AttributeUnavailableReason.NotSdkStyle;
        if (!defaultCompileItems)
            return AttributeUnavailableReason.NoDefaultCompileItems;

        string classFile = Path.Combine(Path.GetDirectoryName(projectFile)!, FileName);
        return File.Exists(classFile) || Directory.Exists(classFile) || IsLink(classFile) || typeDeclared
            ? AttributeUnavailableReason.TypeExists
            : null;
    }

    /// <summary>The reason as XPD063 names it.</summary>
    /// <param name="reason">The reason.</param>
    /// <returns>Its name: <c>noProject</c>, <c>notSdkStyle</c>, …</returns>
    public static string Name(AttributeUnavailableReason reason) => reason switch
    {
        AttributeUnavailableReason.NoProject => "noProject",
        AttributeUnavailableReason.NotSdkStyle => "notSdkStyle",
        AttributeUnavailableReason.NoDefaultCompileItems => "noDefaultCompileItems",
        AttributeUnavailableReason.TypeExists => "typeExists",
        AttributeUnavailableReason.Several => "several",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    // A dangling symlink is neither a file nor a directory, and CreateNew would still fail on it.
    private static bool IsLink(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget is not null;
        }
        catch (IOException)
        {
            return false;
        }
    }

    // A file that isn't readable XML can't be judged SDK-style, so it gets no class.
    private static (bool SdkStyle, bool DefaultCompileItems) ReadProject(string projectFile)
    {
        XmlReaderSettings settings = new()
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
        };

        bool sdkStyle = false;
        bool defaultCompileItems = true;
        try
        {
            using XmlReader reader = XmlReader.Create(projectFile, settings);
            if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "Project")
                return (false, true);
            if (!string.IsNullOrWhiteSpace(reader.GetAttribute("Sdk")))
                sdkStyle = true;

            reader.Read();
            while (!reader.EOF)
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Depth == 1 && reader.LocalName == "Sdk")
                {
                    sdkStyle = true;
                }
                else if (reader.NodeType == XmlNodeType.Element
                    && reader.LocalName is "EnableDefaultCompileItems" or "EnableDefaultItems"
                    && !reader.IsEmptyElement)
                {
                    // Leaves the reader on the node after the element, so it isn't read again.
                    string value = reader.ReadElementContentAsString();
                    if (value.Trim().Equals("false", StringComparison.OrdinalIgnoreCase))
                        defaultCompileItems = false;
                    continue;
                }

                reader.Read();
            }
        }
        catch (XmlException)
        {
            return (false, true);
        }
        catch (IOException)
        {
            return (false, true);
        }
        catch (UnauthorizedAccessException)
        {
            return (false, true);
        }

        return (sdkStyle, defaultCompileItems);
    }
}
