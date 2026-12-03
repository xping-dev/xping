using Xunit;

namespace Acme.Ngp;

// This part lists only an interface the scan doesn't know; the other part names the base class.
public partial class Split : ISplit
{
    [Fact]
    public void InPartOne() { }
}
