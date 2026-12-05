using Xunit;

namespace Left.Tests;

public class DisabledTests
{
    // [Fact]
    // public void CommentedOut()
    // {
    // }

#if false
    [Fact]
    public void CompiledOut()
    {
    }
#endif

    [Fact]
    public void Live()
    {
    }
}
