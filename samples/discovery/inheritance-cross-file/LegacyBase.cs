using Xunit;

namespace Acme.Legacy
{
    // In scope through `global using Acme.Legacy`, but never a base by its simple name: the
    // global alias LegacyBase in GlobalUsings.cs binds that name first (to a package class).
    public abstract class LegacyBase
    {
        [Fact]
        public void Old() { }
    }
}
