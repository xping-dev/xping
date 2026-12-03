using Xunit;

namespace Acme.Ngp;

public abstract class SplitBase
{
    [Fact]
    public void FromSplitBase() { }
}

public partial class Split : SplitBase
{
    [Fact]
    public void InPartTwo() { }
}
