using Xunit;
using Amb.PbuShared;

// A `using` inside a dotted namespace block beats a class in a parent namespace.
namespace Amb.Dotted
{
    public abstract class Base1
    {
        [Fact]
        public void FromParent() { }
    }
}

namespace Amb.DottedShared
{
    public abstract class Base1
    {
        [Fact]
        public void FromUsing() { }
    }
}

namespace Amb.Dotted.Tests
{
    using Amb.DottedShared;

    public class UsingBeatsParent : Base1
    {
    }
}

// A parent namespace's class beats a top-level `using`.
namespace Amb.Pbu
{
    public abstract class Base2
    {
        [Fact]
        public void FromParent() { }
    }
}

namespace Amb.PbuShared
{
    public abstract class Base2
    {
        [Fact]
        public void FromUsing() { }
    }
}

namespace Amb.Pbu.Tests
{
    public class ParentBeatsUsing : Base2
    {
    }
}

// An alias beats a `using` namespace written beside it.
namespace Amb.AliasTarget
{
    public abstract class Real
    {
        [Fact]
        public void FromAlias() { }
    }
}

namespace Amb.AliasUsing
{
    public abstract class Base3
    {
        [Fact]
        public void FromUsing() { }
    }
}

namespace Amb.AliasTests
{
    using Base3 = Amb.AliasTarget.Real;
    using Amb.AliasUsing;

    public class AliasBeatsUsing : Base3
    {
    }
}

// An interface named like an outer namespace's base class: C# binds the name to the interface,
// so the outer class is not the base.
namespace Amb.Iface
{
    public abstract class Base4
    {
        [Fact]
        public void FromOuter() { }
    }
}

namespace Amb.Iface.Tests
{
    public interface Base4
    {
    }

    public class InterfaceHides : Base4
    {
    }
}

// An override in a middle class hides the base test for its descendants.
namespace Amb.Middle
{
    public abstract class Top
    {
        [Fact]
        public virtual void Hidden() { }

        [Fact]
        public void Kept() { }
    }

    public class Middle : Top
    {
        public override void Hidden() { }
    }

    public class Bottom : Middle
    {
    }
}
