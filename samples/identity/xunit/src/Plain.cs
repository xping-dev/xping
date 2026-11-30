// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xunit;

namespace Acme.Shop.Tests
{
    public class PlainTests
    {
        [Fact]
        public void Adds() { }

        [Fact]
        public void Method_With_Underscores() { }

        [Fact]
        public void Overloaded() { }

        [Theory]
        [InlineData(1)]
        public void Overloaded(int x) { _ = x; }
    }

    public class Outer
    {
        public class Inner
        {
            [Fact]
            public void InnerTest() { }

            public class Deeper
            {
                [Fact]
                public void DeeperTest() { }
            }
        }
    }

    public abstract class Base<T>
    {
        [Fact]
        public void GenericBaseTest() { }
    }

    public class IntTests : Base<int> { }

    public abstract class AbstractBase
    {
        [Fact]
        public void InheritedTest() { }
    }

    public class DerivedA : AbstractBase { }
    public class DerivedB : AbstractBase { }

    public class ConcreteBase
    {
        [Fact]
        public void ConcreteBaseTest() { }
    }

    public class ConcreteDerived : ConcreteBase { }

    public class DisplayNameTests
    {
        [Fact(DisplayName = "Checkout works")]
        public void CheckoutWorks() { }

        [Theory(DisplayName = "Priced item")]
        [InlineData(1, "a")]
        [InlineData(2, "b")]
        public void PricedItem(int qty, string sku) { _ = qty; _ = sku; }
    }
}
