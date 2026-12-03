using Xunit;
using Amb.Block.A;
using Amb.Block.B;

namespace Amb.Block.A
{
    public abstract class BlockBase
    {
        [Fact]
        public void FromGood() { }
    }
}

namespace Amb.Block.Tests
{
    // Amb.Block.B.BlockBase is in BlockerBroken.cs, which has a syntax error. It still makes this
    // lookup ambiguous: otherwise Amb.Block.A's would look unique.
    public class BlockedByBrokenFile : BlockBase
    {
    }
}
