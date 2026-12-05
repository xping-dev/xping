using Xunit;

namespace Tools.Tests;

public class ParserTests
{
    /// <summary>Reads one token.</summary>
    [Fact]
    public void ReadsToken()
    {
    }

    // Slow on CI; see the issue tracker.
    [Fact(Skip = "slow")]
    public void ReadsLargeFile()
    {
    }

    // xping:fp 0d6e8b3a-2f41-4c97-9e58-1a7b3c5d2e60
    [Fact]
    public void ReadsEmptyFile()
    {
    }
}
