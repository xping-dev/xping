using Xunit;
using Amb.One;
using Amb.Two;

namespace Amb.One
{
    public abstract class TestBase
    {
        [Fact]
        public void FromOne() { }
    }
}

namespace Amb.Two
{
    public abstract class TestBase
    {
        [Fact]
        public void FromTwo() { }
    }
}

namespace Amb.Both
{
    // Both TestBase classes are in scope through the file's usings: ambiguous, not followed.
    public class BothInScope : TestBase
    {
    }
}
