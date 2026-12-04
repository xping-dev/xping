using Xunit;

namespace Acme.Cart.Tests;

public class CheckoutTests
{
    // Split in two: the payment half keeps the name, the receipt half is a new test.
    [Fact]
    public void Checkout()
    {
        var mailer = new FakeMailer();
        var checkout = new CheckoutService(new PaymentGateway(), mailer);
        var cart = new Cart();
        cart.Add(new Item("SKU-1", 2, 9.99m));

        var order = checkout.PlaceOrder(cart, "ada@example.com");

        Assert.Equal(OrderStatus.Paid, order.Status);
        Assert.Equal(19.98m, order.AmountCharged);
        Assert.True(cart.IsEmpty);
    }

    [Fact]
    public void CheckoutSendsAReceipt()
    {
        var mailer = new FakeMailer();
        var checkout = new CheckoutService(new PaymentGateway(), mailer);
        var cart = new Cart();
        cart.Add(new Item("SKU-1", 2, 9.99m));

        var order = checkout.PlaceOrder(cart, "ada@example.com");

        Assert.Single(mailer.Sent);
        Assert.Equal("ada@example.com", mailer.Sent[0].To);
        Assert.Contains(order.Number, mailer.Sent[0].Subject);
    }

    [Fact]
    public void RefusesAnEmptyCart()
    {
        var checkout = new CheckoutService(new PaymentGateway(), new FakeMailer());

        Assert.Throws<InvalidOperationException>(() => checkout.PlaceOrder(new Cart(), "ada@example.com"));
    }
}
