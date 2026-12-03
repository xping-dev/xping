using System.Threading.Tasks;
using Acme.Billing;
using ApprovalTests;
using NFluent;
using Snapshooter.Xunit;
using VerifyXunit;
using Xunit;

namespace Acme.Billing.Tests;

public class SnapshotTests
{
    [Fact]
    public Task VerifiesTheInvoice()
    {
        var invoice = Invoices.Last;
        return Verify(invoice);
    }

    [Fact]
    public async Task VerifyJsonAndVerifier()
    {
        var invoice = Invoices.Last;
        await VerifyJson(invoice.ToJson());
        await Verifier.Verify(invoice).UseParameters("last");
    }

    [Fact]
    public void Snapshooter()
    {
        var invoice = Invoices.Last;
        Snapshot.Match(invoice);
        invoice.MatchSnapshot();
    }

    [Fact]
    public void ApprovalsAndShouldlyApprovals()
    {
        var invoice = Invoices.Last;
        Approvals.Verify(invoice.ToText());
        invoice.ToText().ShouldMatchApproved();
    }

    [Fact]
    public void NFluent()
    {
        var invoice = Invoices.Last;
        Check.That(invoice.Total).IsEqualTo(30.00m).And.IsStrictlyPositive();
    }
}
