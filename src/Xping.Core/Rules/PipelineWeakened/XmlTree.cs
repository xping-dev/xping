// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Xml;
using System.Xml.Linq;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>An XML file's elements with their lines (Spec 086 §6). A DTD makes it unreadable, so no entity is ever read.</summary>
internal static class XmlTree
{
    private static readonly XmlReaderSettings Settings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };

    /// <summary>The root element; null when the text doesn't parse.</summary>
    /// <param name="text">The file's text.</param>
    public static XElement? Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            using StringReader source = new(text.TrimStart((char)0xFEFF));
            using XmlReader reader = XmlReader.Create(source, Settings);
            return XDocument.Load(reader, LoadOptions.SetLineInfo).Root;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    /// <summary>The child elements with a name, whatever their namespace: old MSBuild files have one.</summary>
    /// <param name="elements">The elements.</param>
    /// <param name="name">The name.</param>
    public static IEnumerable<XElement> Named(this IEnumerable<XElement> elements, string name) =>
        elements.Where(e => string.Equals(e.Name.LocalName, name, StringComparison.Ordinal));

    /// <summary>The line an element starts on.</summary>
    /// <param name="element">The element.</param>
    public static int LineOf(XElement element) => ((IXmlLineInfo)element).LineNumber;

    /// <summary>An element's trimmed text as a setting.</summary>
    /// <param name="element">The element.</param>
    public static SettingValue ValueOf(XElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return new SettingValue(element.Value.Trim(), LineOf(element));
    }
}
