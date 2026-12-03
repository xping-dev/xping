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

        gateway.Verify(g => g.Charge(It.IsAny<decimal>()), Times.Once());
        gateway.Verify(g => g.Connect(), Times.Once);
        gateway.Verify(g => g.Refund(It.IsAny<decimal>()), Times.Never(), "nothing to refund");
    }

    [Fact]
    public void Retries()
    {
        var gateway = new Mock<IPaymentGateway>();
        var sut = new BillingService(gateway.Object);

        sut.PayWithRetry(Invoice.For(30.00m));

        gateway.Verify(g => g.Charge(It.IsAny<decimal>()), Times.Exactly(3));
        gateway.Verify(g => g.Log.Write(It.IsAny<string>()), Times.Between(1, 5, Moq.Range.Inclusive));
        gateway.Verify(g => g.Disconnect(), Times.AtMostOnce());
    }

    [Fact]
    public void AtLeastOneCall()
    {
        var gateway = new Mock<IPaymentGateway>();
        new BillingService(gateway.Object).Pay(Invoice.For(30.00m));

        gateway.Verify(g => g.Connect(), Times.AtLeastOnce());
        gateway.Verify(g => g.Charge(It.IsAny<decimal>()), Times.AtLeast(2));
    }

    [Fact]
    public void PropertiesAndEvents()
    {
        var settings = new Mock<ISettings>();
        new BillingService(settings.Object).Configure();

        settings.VerifyGet(s => s.Currency, Times.Once());
        settings.VerifySet(s => s.Region = "EU", Times.Exactly(1));
        settings.VerifyAdd(s => s.Changed += It.IsAny<EventHandler>(), Times.Once());
        settings.VerifyRemove(s => s.Changed -= It.IsAny<EventHandler>(), Times.Once());
    }

    [Fact]
    public void NothingElse()
    {
        var gateway = new Mock<IPaymentGateway>();
        var mailer = Mock.Of<IMailer>();
        new BillingService(gateway.Object, mailer).Pay(Invoice.For(30.00m));

        gateway.Verify(g => g.Charge(30.00m), Times.Once());
        Mock.Get(mailer).Verify(m => m.Send(It.IsAny<Receipt>()), Times.Once());
        gateway.VerifyNoOtherCalls();
    }

    [Fact]
    public void Swallowed()
    {
        var gateway = new Mock<IPaymentGateway>();
        try
        {
            gateway.Verify(g => g.Charge(It.IsAny<decimal>()), Times.Once());
        }
        catch (MockException)
        {
        }
    }

    [Fact]
    public void ThroughAHelper()
    {
        var gateway = new Mock<IPaymentGateway>();
        new BillingService(gateway.Object).Pay(Invoice.For(30.00m));

        VerifyCharged(gateway, 1);
    }

    [Fact]
    public void NotMoq()
    {
        var hasher = new PasswordHasher();
        var hash = hasher.Hash("pw");

        Assert.True(hasher.Verify("pw", hash));
    }

    private static void VerifyCharged(Mock<IPaymentGateway> mock, int times) =>
        mock.Verify(g => g.Charge(It.IsAny<decimal>()), Times.Exactly(times));
}
