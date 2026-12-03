using Xunit;

namespace Acme.Cross
{
    public abstract class GenericBase<T>
    {
        [Fact]
        public void GenericTest() { }
    }
}

// A base in an enclosing namespace, declared in another block: Acme.Cross.Inner finds
// Acme.Cross's GenericBase<T>.
namespace Acme.Cross.Inner
{
    public class ClosedDerived : GenericBase<int>
    {
    }
}
