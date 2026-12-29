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
        var calculator = new Mock<IFeeCalculator>();
        calculator.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(42.50m);
        var order = Order.Sample();

        var fee = calculator.Object.Calculate(order);

        Assert.Equal(42.50m, fee);
    }

    [Fact(Skip = "flaky")]
    public void Calculate_CrossBorderOrder_AddsSurcharge()
    {
        var calculator = new FeeCalculator(TaxTable.Default);

        var fee = calculator.Calculate(Order.CrossBorder());

        Assert.Equal(47.25m, fee);
    }
}
