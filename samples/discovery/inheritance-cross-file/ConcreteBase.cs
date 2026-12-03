using Xunit;

namespace Acme.Cross;

// Concrete: runs its own test, and so does every class derived from it.
public class ConcreteBase
{
    [Fact]
    public void Own() { }
}

public class ConcreteDerived : ConcreteBase
{
}
