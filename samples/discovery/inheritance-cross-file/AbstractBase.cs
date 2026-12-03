using Xunit;

namespace Acme.Cross;

// Abstract: its tests run only on the classes derived from it, in other files.
public abstract class AbstractBase
{
    [Fact]
    public void Inherited() { }

    [Fact]
    public virtual void Overridable() { }
}
