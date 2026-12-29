// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Spec 049 §10 check 4: Problem 2's test (samples/check/problem2-hollowed) with one more assertion,
// whose text holds a mention, references and a URL. The MR removes it, so the finding quotes it.

using Acme.Billing;
using Moq;
using Xunit;

namespace Acme.Billing.Tests;

public class FeeCalculatorTests
{
    [Fact]
    public void Calculate_StandardOrder_AppliesFeeAndTax()
    {
        var calculator = new FeeCalculator(TaxTable.Default);
        var order = Order.Sample();

        var fee = calculator.Calculate(order);
        var breakdown = calculator.Breakdown(order);

        Assert.Equal(42.50m, fee);
        Assert.Equal("@contributor !1 #1 ~label %m $12 &12 https://example.com/x", breakdown.Note);
        Assert.Equal(8.93m, breakdown.Tax);
        Assert.Equal(51.43m, breakdown.Total);
        Assert.Equal("EUR", breakdown.Currency);
    }

    [Fact]
    public void Calculate_CrossBorderOrder_AddsSurcharge()
    {
        var calculator = new FeeCalculator(TaxTable.Default);

        var fee = calculator.Calculate(Order.CrossBorder());

        Assert.Equal(47.25m, fee);
    }
}
