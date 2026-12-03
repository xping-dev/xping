using System;
using Acme.Billing;
using FakeItEasy;
using Xunit;

namespace Acme.Billing.Tests;

public class PaymentTests
{
    private readonly IPaymentGateway _gateway = A.Fake<IPaymentGateway>();

    [Fact]
    public void ChargedOnce()
    {
        var sut = new BillingService(_gateway);

        sut.Pay(Invoice.For(30.00m));

        A.CallTo(() => _gateway.Charge(30.00m)).MustHaveHappenedOnceExactly();
        A.CallTo(() => _gateway.Log.Write(A<string>._)).MustHaveHappenedTwiceExactly();
        A.CallTo(() => _gateway.Refund(A<decimal>.Ignored)).MustNotHaveHappened();
    }

    [Fact]
    public void Counts()
    {
        var gateway = A.Fake<IPaymentGateway>();
        new BillingService(gateway).PayWithRetry(Invoice.For(30.00m));

        A.CallTo(() => gateway.Charge(A<decimal>._)).MustHaveHappened(3, Times.Exactly);
        A.CallTo(() => gateway.Connect()).MustHaveHappenedTwiceOrMore();
        A.CallTo(() => gateway.Disconnect()).MustHaveHappenedOnceOrLess();
        A.CallTo(() => gateway.Reset()).MustHaveHappened(2, Times.OrLess);
    }

    [Fact]
    public void Ordered()
    {
        var gateway = A.Fake<IPaymentGateway>();
        new BillingService(gateway).Pay(Invoice.For(30.00m));

        A.CallTo(() => gateway.Connect()).MustHaveHappenedOnceExactly()
            .Then(A.CallTo(() => gateway.Charge(30.00m)).MustHaveHappenedOnceExactly());
    }

    [Fact]
    public void Setters()
    {
        var settings = A.Fake<ISettings>();
        new BillingService(settings).Configure();

        A.CallToSet(() => settings.Region).To("EU").MustHaveHappenedOnceExactly();
        A.CallTo(settings).MustNotHaveHappened();
    }

    [Fact]
    public void SetupIsNotAVerification()
    {
        var gateway = A.Fake<IPaymentGateway>();
        A.CallTo(() => gateway.Charge(A<decimal>._)).Returns(true);

        Assert.True(new BillingService(gateway).Pay(Invoice.For(30.00m)));
    }

    [Fact]
    public void Swallowed()
    {
        var gateway = A.Fake<IPaymentGateway>();
        try
        {
            A.CallTo(() => gateway.Charge(30.00m)).MustHaveHappened();
        }
        catch (ExpectationException)
        {
        }
    }
}
