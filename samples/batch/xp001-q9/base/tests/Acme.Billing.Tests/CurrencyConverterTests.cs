using Acme.Billing;
using FluentAssertions;
using Xunit;

namespace Acme.Billing.Tests;

public class CurrencyConverterTests
{
    [Fact]
    public void ConvertToUsd_UsesTheDailyRate()
    {
        var converter = new CurrencyConverter(RateTable.Fixed(1.0825m));

        var x = converter.ConvertToUsd(100.0);

        x.Should().BeApproximately(108.25, 0.001);
    }
}
