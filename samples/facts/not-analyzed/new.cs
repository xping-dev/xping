using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class TaxTableTests
{
    [Fact]
    public void Lookup_Germany_IsNineteenPercent()
    {
        var table = TaxTable.Default;

        var rate = table.Lookup("DE";

        Assert.Equal(0.19m, rate);
    }

    [Fact]
    public void Lookup_Austria_IsTwentyPercent(
    {
        Assert.Equal(0.20m, TaxTable.Default.Lookup("AT"));
    }
}
