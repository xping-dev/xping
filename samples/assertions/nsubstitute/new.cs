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

        await gateway.Received().ChargeAsync(30.00m);
        gateway.Received().Log.Write(Arg.Any<string>());
        gateway.Received(retries).Refund(Arg.Any<decimal>());
    }

    [Fact]
    public void AnyArguments()
    {
        var gateway = Substitute.For<IPaymentGateway>();
        new BillingService(gateway).Pay(Invoice.For(30.00m));

        gateway.ReceivedWithAnyArgs().Charge(default);
        gateway.Received(1, 2).Refund(default);
    }

    [Fact]
    public void PropertiesAndEvents()
    {
        var settings = Substitute.For<ISettings>();
        new BillingService(settings).Configure();

        _ = settings.Received().Currency;
        settings.Received().Changed += Arg.Any<EventHandler>();
    }

    [Fact]
    public void Ordered()
    {
        var gateway = Substitute.For<IPaymentGateway>();
        new BillingService(gateway).Pay(Invoice.For(30.00m));

        gateway.Received().Connect();
        gateway.Received().Charge(30.00m);
    }

    [Fact]
    public void Swallowed()
    {
        var gateway = Substitute.For<IPaymentGateway>();
        try
        {
            gateway.Received(1).Charge(30.00m);
        }
        catch (Exception) when (gateway is null)
        {
        }
    }
}
