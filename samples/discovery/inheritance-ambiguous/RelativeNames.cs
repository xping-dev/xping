using Xunit;

namespace Shared
{
    public abstract class Base
    {
        [Fact]
        public void FromGlobalShared() { }
    }

    public abstract class TestBase
    {
        [Fact]
        public void FromGlobalTestBase() { }
    }
}

namespace Acme.Shared
{
    public abstract class Base
    {
        [Fact]
        public void FromAcmeShared() { }
    }
}

namespace Acme.Tests
{
    // The alias target is looked up from Acme.Tests outwards: Acme.Shared.Base, not the global one.
    using B = Shared.Base;

    public class AliasTargetIsRelative : B
    {
    }
}

namespace Acme.Tests
{
    // So is a `using` namespace written in a namespace block: Acme.Shared, not the global Shared.
    using Shared;

    public class UsingIsRelative : Base
    {
    }
}

namespace Amb.Qual.Shared
{
    public abstract class TestBase
    {
        [Fact]
        public void FromRelative() { }
    }
}

namespace Amb.Qual.Tests
{
    // A qualified name is resolved relative to the enclosing namespace: Amb.Qual.Shared.TestBase.
    public class QualifiedIsRelative : Shared.TestBase
    {
    }
}
