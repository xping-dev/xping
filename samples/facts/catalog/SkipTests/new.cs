using Acme.Catalog;
using NUnit.Framework;

namespace Acme.Catalog.Tests;

public class SkipTests
{
    [Test]
    [Ignore("waiting for the tax service sandbox")]
    public void Tax_IsAddedToTheBasePrice()
    {
        var price = Prices.Base.WithTax();

        Assert.That(price, Is.EqualTo(11.90m));
    }

    [Test, Explicit("runs against the live sandbox")]
    public void Sandbox_PublishesThePrices()
    {
        var sandbox = Sandbox.Connect();

        Assert.That(sandbox.Publish(Prices.All), Is.True);
    }

    [Test]
    public void Rates_AreFresh()
    {
        if (!Sandbox.IsUp)
            Assert.Ignore("sandbox down");

        Assert.That(Sandbox.RatesAge, Is.LessThan(TimeSpan.FromDays(1)));
    }

    [Test]
    public void Rates_ArePublished()
    {
        Assert.Inconclusive("no rates published yet");
    }

    [TestCase(19)]
    [TestCase(7, Ignore = "the reduced rate is not live yet")]
    public void Rates_ApplyToTheBasePrice(int rate)
    {
        Assert.That(Prices.Base.WithRate(rate), Is.GreaterThan(Prices.Base));
    }
}
