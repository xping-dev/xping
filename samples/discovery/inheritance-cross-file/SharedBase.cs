using Xunit;

namespace Acme.Shared
{
    // Found by a `using` in another file.
    public abstract class SharedBase
    {
        [Fact]
        public void SharedTest() { }
    }
}

namespace Acme.Global
{
    // Found by a `global using` in a third file.
    public abstract class GlobalBase
    {
        [Fact]
        public void GlobalTest() { }
    }
}
