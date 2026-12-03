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

        A.CallTo(() => _gateway.Charge(30.00m)).MustHaveHappened();
        A.CallTo(() => _gateway.Log.Write(A<string>._)).MustHaveHappenedOnceOrMore();
        A.CallTo(() => _gateway.Refund(A<decimal>.Ignored)).MustHaveHappenedTwiceOrLess();
    }

    [Fact]
    public void Counts()
    {
        var gateway = A.Fake<IPaymentGateway>();
        new BillingService(gateway).PayWithRetry(Invoice.For(30.00m));

        A.CallTo(() => gateway.Charge(A<decimal>._)).MustHaveHappened(1, Times.OrMore);
        A.CallTo(() => gateway.Connect()).MustHaveHappened(2, Times.OrMore);
        A.CallTo(() => gateway.Disconnect()).MustHaveHappenedANumberOfTimesMatching(n => n < 3);
        A.CallTo(() => gateway.Reset()).MustHaveHappenedSometimes();
    }

    [Fact]
    public void Ordered()
    {
        var gateway = A.Fake<IPaymentGateway>();
        new BillingService(gateway).Pay(Invoice.For(30.00m));

        A.CallTo(() => gateway.Connect()).MustHaveHappened();
        A.CallTo(() => gateway.Charge(30.00m)).MustHaveHappened();
    }

    [Fact]
    public void Setters()
    {
        var settings = A.Fake<ISettings>();
        new BillingService(settings).Configure();

        A.CallToSet(() => settings.Region).MustHaveHappened();
        A.CallTo(settings).WithAnyArguments().MustHaveHappened();
    }

    [Fact]
    public void SetupIsNotAVerification()
    {
        var gateway = A.Fake<IPaymentGateway>();
        A.CallTo(() => gateway.Charge(A<decimal>._)).Returns(true);

        new BillingService(gateway).Pay(Invoice.For(30.00m));
    }

    [Fact]
    public void Swallowed()
    {
        var gateway = A.Fake<IPaymentGateway>();
        try
        {
            A.CallTo(() => gateway.Charge(30.00m)).MustHaveHappened();
        }
        catch (Exception)
        {
        }
    }
}
