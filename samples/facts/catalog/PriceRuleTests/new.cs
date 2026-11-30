using AutoFixture;
using Xunit;

namespace Acme.Catalog.Tests;

public abstract class PriceRuleTests<TRule>
    where TRule : IPriceRule
{
    // xping:fp 0c6f1d2a-7b3e-4c5d-9e8f-1a2b3c4d5e6f
    [TestFingerprint("3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93")]
    [Theory]
    [InlineData(10.00, 9.00)]
    [InlineData(20.00, 18.00)]
    public void Apply_ReducesThePrice(double price, double expected)
    {
        var fixture = new Fixture();
        var rule = fixture.Create<TRule>();

        var result = rule.Apply(price);

        Assert.Equal(expected, result);
    }
}

public sealed class DiscountRuleTests : PriceRuleTests<DiscountRule>
{
}

public sealed class VoucherRuleTests : PriceRuleTests<VoucherRule>
{
    [Fact]
    public void Apply_ExpiredVoucher_KeepsThePrice()
    {
        var rule = new VoucherRule(expires: Dates.Yesterday);

        var result = rule.Apply(10.00);

        Assert.Equal(10.00, result);
    }
}

public class PriceRuleRegistryTests
{
    [Fact]
    public void Find_KnownName_ReturnsTheRule()
    {
        var registry = new Fixture().Create<PriceRuleRegistry>();

        var rule = registry.Find("voucher");

        Assert.IsType<VoucherRule>(rule);
    }

    [Fact]
    public void Default_HasRules()
    {
        Assert.NotEmpty(PriceRuleRegistry.Default.Rules);
    }
}
