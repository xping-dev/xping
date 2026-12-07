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

    // xping:fp 00000000-0000-4000-8000-000000000001
    [Fact]
    public void Live()
    {
    }
}
