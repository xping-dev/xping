// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xping.Analyzers.CSharp;
using Xping.Cli.Fingerprints;

namespace Xping.Cli.Tests.Fingerprints;

/// <summary>Spec 042 §7.3: the class <c>--attribute</c> adds, and when a project can take it.</summary>
public sealed class AttributeClassFileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("xping-attribute-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Project(string text)
    {
        string path = Path.Combine(_root, "Shop.Tests.csproj");
        File.WriteAllText(path, text);
        return path;
    }

    [Theory]
    [InlineData(LanguageVersion.CSharp3)]
    [InlineData(LanguageVersion.Latest)]
    public void TheAttributeClassCompilesUnderCSharp3(LanguageVersion version)
    {
        const string Usage = "class CartTests { [Xping.TestFingerprint(\"3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93\")] public void AddsItem() { } }";
        CSharpParseOptions options = new(version);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        CSharpCompilation compilation = CSharpCompilation.Create(
            "Shop.Tests",
            [
                CSharpSyntaxTree.ParseText(AttributeClassFile.Text("\n"), options, cancellationToken: cancellationToken),
                CSharpSyntaxTree.ParseText(Usage, options, cancellationToken: cancellationToken),
            ],
            [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                .Split(Path.PathSeparator)
                .Where(p => Path.GetFileName(p) is "System.Runtime.dll" or "System.Private.CoreLib.dll")
                .Select(p => MetadataReference.CreateFromFile(p))],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Assert.Empty(compilation.GetDiagnostics(cancellationToken).Where(d => d.Severity >= DiagnosticSeverity.Warning));
    }

    [Fact]
    public void TheWriterAcceptsTheClass() =>
        Assert.Equal(
            [AttributeClassFile.Class],
            new CSharpFingerprintWriter().FindAttributeClasses(AttributeClassFile.FileName, AttributeClassFile.Text("\r\n"), CancellationToken.None));

    [Fact]
    public void EveryLineEndsWithTheGivenLineEnd()
    {
        string text = AttributeClassFile.Text("\r\n");

        Assert.EndsWith("}\r\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", text.Replace("\r\n", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal(12, text.Split("\r\n").Length - 1);
    }

    [Theory]
    [InlineData("<Project>\r\n</Project>\r\n", "\r\n")]
    [InlineData("<Project>\n</Project>\r\n", "\n")]
    [InlineData("<Project>\r</Project>", "\r")]
    [InlineData("<Project></Project>", "\n")]
    public void TheLineEndIsTheProjectFilesFirst(string project, string lineEnd) =>
        Assert.Equal(lineEnd, AttributeClassFile.LineEndOf(System.Text.Encoding.UTF8.GetBytes(project)));

    [Theory]
    [InlineData("utf-16", "\r\n")]
    [InlineData("utf-16", "\n")]
    [InlineData("utf-16", "\r")]
    [InlineData("utf-16BE", "\r\n")]
    [InlineData("utf-16BE", "\r")]
    public void AUtf16ProjectFileKeepsItsLineEnd(string encoding, string lineEnd)
    {
        System.Text.Encoding text = System.Text.Encoding.GetEncoding(encoding);
        byte[] project = [.. text.GetPreamble(), .. text.GetBytes("<Project>" + lineEnd + "</Project>" + lineEnd)];

        Assert.Equal(lineEnd, AttributeClassFile.LineEndOf(project));
    }

    [Fact]
    public void AnSdkStyleProjectTakesTheClass()
    {
        Assert.Null(AttributeClassFile.Check(Project("<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><EnableDefaultItems>true</EnableDefaultItems></PropertyGroup></Project>"), typeDeclared: false));
        Assert.Null(AttributeClassFile.Check(Project("<Project><Sdk Name=\"Microsoft.NET.Sdk\" /></Project>"), typeDeclared: false));
    }

    [Theory]
    [InlineData("<Project ToolsVersion=\"15.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\"></Project>")]
    [InlineData("<?xml version=\"1.0\"?><!DOCTYPE Project [<!ENTITY e \"x\">]><Project Sdk=\"Microsoft.NET.Sdk\">&e;</Project>")]
    [InlineData("not xml")]
    public void AnOldStyleOrUnreadableProjectIsNotSdkStyle(string project) =>
        Assert.Equal(AttributeUnavailableReason.NotSdkStyle, AttributeClassFile.Check(Project(project), typeDeclared: false));

    [Theory]
    [InlineData("EnableDefaultCompileItems")]
    [InlineData("EnableDefaultItems")]
    public void DefaultCompileItemsTurnedOffRefuseTheClass(string property) =>
        Assert.Equal(
            AttributeUnavailableReason.NoDefaultCompileItems,
            AttributeClassFile.Check(Project($"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><{property}>False</{property}><Nullable>enable</Nullable></PropertyGroup></Project>"), typeDeclared: false));

    [Fact]
    public void AnExistingFileOrTypeRefusesTheClass()
    {
        string project = Project("<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");

        Assert.Equal(AttributeUnavailableReason.TypeExists, AttributeClassFile.Check(project, typeDeclared: true));
        File.WriteAllText(Path.Combine(_root, AttributeClassFile.FileName), "// mine");
        Assert.Equal(AttributeUnavailableReason.TypeExists, AttributeClassFile.Check(project, typeDeclared: false));
    }
}
