using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class ReceiptTests
{
    // [Fact]
    // public void Print_IncludesTheTotal()
    // {
    //     var receipt = Receipt.For(Order.Sample());
    //
    //     var text = receipt.Print();
    //
    //     Assert.Contains("Total: 51.43", text);
    // }

#if false
    [Fact]
    public void Print_IncludesTheVatNumber()
    {
        var receipt = Receipt.For(Order.Sample());

        var text = receipt.Print();

        Assert.Contains("VAT: DE123456789", text);
    }
#endif

    public void Email_SendsToTheCustomer()
    {
        var mailer = new RecordingMailer();
        var receipt = Receipt.For(Order.Sample());

        receipt.Email(mailer);

        Assert.Single(mailer.Sent);
    }
}
