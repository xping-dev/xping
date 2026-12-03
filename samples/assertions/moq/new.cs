using System;
using Acme.Billing;
using Moq;
using Xunit;

namespace Acme.Billing.Tests;

public class PaymentTests
{
    [Fact]
    public void ChargedOnce()
    {
        var gateway = new Mock<IPaymentGateway>();
        var sut = new BillingService(gateway.Object);

        sut.Pay(Invoice.For(30.00m));

        gateway.Verify(g => g.Charge(It.IsAny<decimal>()));
        gateway.Verify(g => g.Connect(), "connected");
        gateway.Verify(g => g.Refund(It.IsAny<decimal>()), Times.AtMost(1), "nothing to refund");
    }

    [Fact]
    public void Retries()
    {
        var gateway = new Mock<IPaymentGateway>();
        var sut = new BillingService(gateway.Object);

        sut.PayWithRetry(Invoice.For(30.00m));

        gateway.Verify(g => g.Charge(It.IsAny<decimal>()), Times.AtLeast(1));
        gateway.Verify(g => g.Log.Write(It.IsAny<string>()), Times.Between(0, 10, Moq.Range.Exclusive));
        gateway.Verify(g => g.Disconnect(), Times.Frobnicate());
    }

    [Fact]
    public void AtLeastOneCall()
    {
        var gateway = new Mock<IPaymentGateway>();
        var times = Times.AtLeastOnce();
        new BillingService(gateway.Object).Pay(Invoice.For(30.00m));

        gateway.Verify(g => g.Connect(), Times.AtLeast(1));
        gateway.Verify(g => g.Charge(It.IsAny<decimal>()), times);
    }

    [Fact]
    public void PropertiesAndEvents()
    {
        var settings = new Mock<ISettings>();
        new BillingService(settings.Object).Configure();

        settings.VerifyGet(s => s.Currency);
        settings.VerifySet(s => s.Region = It.IsAny<string>());
        settings.VerifyAdd(s => s.Changed += It.IsAny<EventHandler>());
        settings.VerifyRemove(s => s.Changed -= It.IsAny<EventHandler>());
    }

    [Fact]
    public void NothingElse()
    {
        var gateway = new Mock<IPaymentGateway>(MockBehavior.Strict);
        var mailer = Mock.Of<IMailer>();
        new BillingService(gateway.Object, mailer).Pay(Invoice.For(30.00m));

        gateway.Verify();
        Mock.Verify(Mock.Get(mailer));
        Mock.VerifyAll(gateway, Mock.Get(mailer));
        gateway.VerifyAll();
    }

    [Fact]
    public void Swallowed()
    {
        var gateway = new Mock<IPaymentGateway>();
        try
        {
            gateway.Verify(g => g.Charge(It.IsAny<decimal>()), Times.Once());
        }
        catch (InvalidOperationException)
        {
        }
    }

    [Fact]
    public void ThroughAHelper()
    {
        var gateway = new Mock<IPaymentGateway>();
        new BillingService(gateway.Object).Pay(Invoice.For(30.00m));

        VerifyCharged(gateway, 0);
    }

    [Fact]
    public void NotMoq()
    {
        var hasher = new PasswordHasher();
        var hash = hasher.Hash("pw");

        hasher.Verify("pw", hash);
    }

    private static void VerifyCharged(Mock<IPaymentGateway> mock, int times) =>
        mock.Verify(g => g.Charge(It.IsAny<decimal>()), Times.AtLeast(times));
}
