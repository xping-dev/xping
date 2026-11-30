// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using NUnit.Framework;

namespace Acme.Shop.Tests
{
    public class PlainTests
    {
        [Test]
        public void Adds() { }

        [Test]
        public void Method_With_Underscores() { }

        [Test]
        public void Overloaded() { }

        [TestCase(1)]
        public void Overloaded(int x) { _ = x; }
    }

    public class Outer
    {
        public class Inner
        {
            [Test]
            public void InnerTest() { }

            public class Deeper
            {
                [Test]
                public void DeeperTest() { }
            }
        }
    }

    [TestFixture(typeof(int))]
    [TestFixture(typeof(string))]
    public class GenericFixture<T>
    {
        [Test]
        public void GenericFixtureTest() { }
    }

    public abstract class Base<T>
    {
        [Test]
        public void GenericBaseTest() { }
    }

    public class IntTests : Base<int> { }

    public abstract class AbstractBase
    {
        [Test]
        public void InheritedTest() { }
    }

    public class DerivedA : AbstractBase { }
    public class DerivedB : AbstractBase { }

    public class ConcreteBase
    {
        [Test]
        public void ConcreteBaseTest() { }
    }

    public class ConcreteDerived : ConcreteBase { }

    public class DisplayNameTests
    {
        [Test(Description = "Checkout works")]
        public void CheckoutWorks() { }

        [TestCase(1, "a", TestName = "Custom name")]
        [TestCase(2, "b", TestName = "{m}_qty{a}")]
        [TestCase(3, "c", Description = "Priced item")]
        public void PricedItem(int qty, string sku) { _ = qty; _ = sku; }
    }
}
