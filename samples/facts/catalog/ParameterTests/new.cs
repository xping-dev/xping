using Acme.Catalog;
using Moq;
using Xunit;

namespace Acme.Catalog.Tests;

public class ParameterTests
{
    [Fact]
    public void Convert_IsCloseToTheRate()
    {
        var converter = new CurrencyConverter(RateTable.Fixed(1.0825m));

        var usd = converter.ConvertToUsd(100.0);
        var rounded = converter.Round(usd);

        Assert.Equal(108.25, usd, tolerance: 0.001);
        Assert.Equal(108.25, rounded, 2);
    }

    [Fact]
    public void Publish_SendsEveryPrice()
    {
        var gateway = new Mock<IPriceGateway>();
        gateway.Setup(g => g.Send(It.IsAny<Price>()));
        var publisher = new PricePublisher(gateway.Object);

        publisher.Publish(Price.Of("apple", 10.00m), Price.Of("pear", 2.50m));

        gateway.Verify(g => g.Send(It.IsAny<Price>()), Times.Exactly(2));
        gateway.Verify(g => g.Connect(), Times.AtLeastOnce());
        gateway.Verify(g => g.Retry(It.IsAny<Price>()), Times.AtMost(3));
    }

    [Fact]
    public void Discount_IsOnTheScale()
    {
        var limit = 10;
        var rater = new DiscountRater();

        var discount = rater.Rate(Customer.Sample());

        Assert.InRange(discount, 1, 10);
        Assert.True(limit > 0);
    }

    private readonly CurrencyConverter _sut;

    public ParameterTests()
    {
        _sut = new CurrencyConverter(RateTable.Fixed(1.0825m));
    }

    [Fact]
    public void Convert_RoundsToCents()
    {
        var usd = _sut.ConvertToUsd(10.0);

        Assert.Equal(10.83, usd, 2);
    }
}
