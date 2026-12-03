using Xunit;

namespace Acme.Discovery.Comments;

public class CommentTests
{
    // xping:fp fp-above-attributes
    [Fact]
    public void AboveAttributes() { }

    [Fact]
    // xping:fp fp-between-lists
    [Trait("Category", "Unit")]
    public void BetweenAttributeLists() { }

    [Fact]
    // xping:fp fp-before-modifiers
    public void BetweenAttributesAndModifiers() { }

    // xping:fp fp-above-doc
    /// <summary>A documented test.</summary>
    [Fact]
    public void AboveADocComment() { }

    // xping:fp fp-blank-line

    [Fact]
    public void BrokenByABlankLine() { }

    // xping:fp fp-block-comment
    /* A block comment. */
    [Fact]
    public void BrokenByABlockComment() { }

    // xping:fp fp-directive
#pragma warning disable CA1822
    [Fact]
    public void BrokenByADirective() { }
#pragma warning restore CA1822

    // xping:fp fp-code
    private readonly int _field = 1;
    [Fact]
    public void BrokenByCode() { }

    // xping:fpx fp-not-a-marker
    [Fact]
    public void NotAMarker() { }
}
