using Xunit;

namespace Tools.Tests;

public class ParserTests
{
    /// <summary>Reads one token.</summary>
    // xping:fp 00000000-0000-4000-8000-000000000004
    [Fact]
    public void ReadsToken()
    {
    }

    // Slow on CI; see the issue tracker.
    // xping:fp 00000000-0000-4000-8000-000000000005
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
