using Xunit;

namespace Amb.Elsewhere
{
    public abstract class LoneBase
    {
        [Fact]
        public void LoneTest() { }
    }
}

namespace Amb.Out
{
    // The only LoneBase in the scan is in a namespace not visible from here; the real base may
    // be a same-named class in a package. Not followed.
    public class OutOfScope : LoneBase
    {
    }
}
