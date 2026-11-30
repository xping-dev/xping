using Acme.Billing;
using Xunit;

namespace Acme.Billing.Tests;

public class ExportTests
{
    [Fact]
    public void ExportPath_JoinsWithABackslash()
    {
        var exporter = new CsvExporter();

        var path = exporter.ExportPath("a", "b");

        Assert.Equal(@"a\b", path);
    }

    [Fact]
    public void Export_StandardOrder_WritesTheQuotedFee()
    {
        var region = Region.Default;
        var exporter = new CsvExporter();
        var want = Quotes.Standard().Fee;

        var fee = exporter.Export(Order.Sample()).Fee;

        Assert.Equal(want, fee);
    }
}
