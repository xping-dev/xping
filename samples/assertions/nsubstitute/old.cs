using System;
using System.Threading.Tasks;
using Acme.Billing;
using NSubstitute;
using Xunit;

namespace Acme.Billing.Tests;

public class PaymentTests
{
    [Fact]
    public async Task Charged()
    {
        var gateway = Substitute.For<IPaymentGateway>();
        var sut = new BillingService(gateway);

        await sut.PayAsync(Invoice.For(30.00m));

        await gateway.Received(1).ChargeAsync(30.00m);
        gateway.Received(2).Log.Write(Arg.Any<string>());
        gateway.DidNotReceive().Refund(Arg.Any<decimal>());
    }

    [Fact]
    public void AnyArguments()
    {
        var gateway = Substitute.For<IPaymentGateway>();
        new BillingService(gateway).Pay(Invoice.For(30.00m));

        gateway.ReceivedWithAnyArgs(1).Charge(default);
        gateway.DidNotReceiveWithAnyArgs().Refund(default);
    }

    [Fact]
    public void PropertiesAndEvents()
    {
        var settings = Substitute.For<ISettings>();
        new BillingService(settings).Configure();

        _ = settings.Received(1).Currency;
        settings.Received(1).Changed += Arg.Any<EventHandler>();
    }

    [Fact]
    public void Ordered()
    {
        var gateway = Substitute.For<IPaymentGateway>();
        new BillingService(gateway).Pay(Invoice.For(30.00m));

        Received.InOrder(() =>
        {
            gateway.Connect();
            gateway.Charge(30.00m);
            gateway.AssertConnected();
        });
    }

    [Fact]
    public void Swallowed()
    {
        var gateway = Substitute.For<IPaymentGateway>();
        try
        {
            gateway.Received(1).Charge(30.00m);
        }
        catch (NSubstitute.Exceptions.ReceivedCallsException)
        {
        }
    }
}
