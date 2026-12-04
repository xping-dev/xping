using Xunit;

namespace Acme.Text.Tests;

public class TextTests
{
    [Fact]
    public void InAString()
    {
        string id = "5b6c7d8e-9f0a-4b1c-8d2e-3f4a5b6c7d8e";
        Assert.NotNull(id);
    }

    // Copied from 5b6c7d8e-9f0a-4b1c-8d2e-3f4a5b6c7d8e, see the ticket.
    [Fact]
    public void InAPlainComment() { }

    /* xping:fp 5b6c7d8e-9f0a-4b1c-8d2e-3f4a5b6c7d8e */
    [Fact]
    public void InABlockComment() { }

    [TestFingerprint("5b6c7d8e-9f0a-4b1c-8d2e-3f4a5b6c7d8e")]
    public void NotATest() { }

    // xping:fp 5b6c7d8e-9f0a-4b1c-8d2e-3f4a5b6c7d8e

    [Fact]
    public void CutOffByABlankLine() { }
}
