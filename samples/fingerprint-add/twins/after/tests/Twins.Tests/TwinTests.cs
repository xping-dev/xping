using Xunit;

namespace Twins.Tests;

public class TwinTests
{
#if NET8_0
    // xping:fp 00000000-0000-4000-8000-000000000007
    [Fact]
    public void ElseNone()
    {
    }
#else
    // xping:fp 00000000-0000-4000-8000-000000000007
    [Fact]
    public void ElseNone()
    {
    }
#endif

#if NET8_0
    // xping:fp 1d2c3b4a-5e6f-4a7b-8c9d-0e1f2a3b4c5d
    [Fact]
    public void ElseOne()
    {
    }
#else
    // xping:fp 1d2c3b4a-5e6f-4a7b-8c9d-0e1f2a3b4c5d
    [Fact]
    public void ElseOne()
    {
    }
#endif

#if NET8_0
    // xping:fp 2e3d4c5b-6f7a-4b8c-9d0e-1f2a3b4c5d6e
    [Fact]
    public void ElseTwo()
    {
    }
#else
    // xping:fp 3f4e5d6c-7a8b-4c9d-8e0f-2a3b4c5d6e7f
    [Fact]
    public void ElseTwo()
    {
    }
#endif

#if NET8_0_OR_GREATER
    // xping:fp 00000000-0000-4000-8000-000000000008
    [Fact]
    public void SplitNone()
    {
    }
#endif
#if NETFRAMEWORK
    // xping:fp 00000000-0000-4000-8000-000000000008
    [Fact]
    public void SplitNone()
    {
    }
#endif

#if NET8_0_OR_GREATER
    // xping:fp 4a5f6e7d-8b9c-4d0e-9f1a-3b4c5d6e7f8a
    [Fact]
    public void SplitOne()
    {
    }
#endif
#if NETFRAMEWORK
    // xping:fp 4a5f6e7d-8b9c-4d0e-9f1a-3b4c5d6e7f8a
    [Fact]
    public void SplitOne()
    {
    }
#endif

#if NET8_0_OR_GREATER
    // xping:fp 5b6a7f8e-9c0d-4e1f-8a2b-4c5d6e7f8a9b
    [Fact]
    public void Disagree()
    {
    }
#endif
#if NETFRAMEWORK
    // xping:fp 6c7b8a9f-0d1e-4f2a-9b3c-5d6e7f8a9b0c
    [Fact]
    public void Disagree()
    {
    }
#endif
#if NETSTANDARD
    [Fact]
    public void Disagree()
    {
    }
#endif
}
