// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Xml;
using Xping.Evidence.Results;

namespace Xping.Evidence.Tests.Results;

/// <summary>The shared XML setup (Spec 020 §4.1, §4.2, §11). Spec 021 adds its TRX cases here.</summary>
public sealed class ResultXmlTests
{
    [Theory]
    [InlineData("<testsuites/>", "testsuites")]
    [InlineData("﻿<?xml version=\"1.0\"?>\n<!-- c --><?pi x?>\n<!DOCTYPE testsuite>\n  <testsuite name=\"a\">", "testsuite")]
    [InlineData("<j:testsuites xmlns:j=\"urn:x\">", "testsuites")]
    [InlineData("<TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\">", "TestRun")]
    public void TheRootIsTheFirstElement(string head, string root) =>
        Assert.Equal(root, ResultXml.RootElement(Encoding.UTF8.GetBytes(head)));

    [Theory]
    [InlineData("")]
    [InlineData("{\"schemaVersion\":\"1.0\"}")]
    [InlineData("text <testsuites>")]
    [InlineData("<!-- a comment cut sho")]
    [InlineData("<?xml version=\"1.0\"?>")]
    [InlineData("<testsuites name=\"cut")]
    public void NoRootIsNull(string head) => Assert.Null(ResultXml.RootElement(Encoding.UTF8.GetBytes(head)));

    [Fact]
    public void BytesThatAreNotTextAreNoRoot() =>
        Assert.Null(ResultXml.RootElement(new byte[] { 0xFF, 0xFE, 0x00, 0xD8, 0x3C, 0x00 }));

    [Fact]
    public void TheReaderNeverExpandsAnEntity()
    {
        const string Xml = "<!DOCTYPE r [<!ENTITY e \"expanded\">]><r>&e;</r>";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Xml));
        using XmlReader reader = ResultXml.CreateReader(stream);

        XmlException e = Assert.Throws<XmlException>(() =>
        {
            while (reader.Read())
            {
            }
        });
        Assert.Contains("undeclared entity", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheReaderLeavesTheStreamOpen()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("<r/>"));
        using (XmlReader reader = ResultXml.CreateReader(stream))
            reader.Read();

        Assert.True(stream.CanRead);
    }
}
