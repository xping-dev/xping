// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: DoNotParallelize]

namespace Acme.Shop.Tests
{
    [TestClass]
    public class PlainTests
    {
        [TestMethod]
        public void Adds() { }

        [TestMethod]
        public void Method_With_Underscores() { }

        [TestMethod]
        public void Overloaded() { }

        [TestMethod]
        [DataRow(1)]
        public void Overloaded(int x) { _ = x; }
    }

    public class Outer
    {
        [TestClass]
        public class Inner
        {
            [TestMethod]
            public void InnerTest() { }

            [TestClass]
            public class Deeper
            {
                [TestMethod]
                public void DeeperTest() { }
            }
        }
    }

    public abstract class Base<T>
    {
        [TestMethod]
        public void GenericBaseTest() { }
    }

    [TestClass]
    public class IntTests : Base<int> { }

    public abstract class AbstractBase
    {
        [TestMethod]
        public void InheritedTest() { }
    }

    [TestClass]
    public class DerivedA : AbstractBase { }
    [TestClass]
    public class DerivedB : AbstractBase { }

    [TestClass]
    public class ConcreteBase
    {
        [TestMethod]
        public void ConcreteBaseTest() { }
    }

    [TestClass]
    public class ConcreteDerived : ConcreteBase { }

    [TestClass]
    public class DisplayNameTests
    {
        [TestMethod("Checkout works")]
        public void CheckoutWorks() { }

        [TestMethod(DisplayName = "Checkout via property")]
        public void CheckoutViaProperty() { }

        // MSTest 4: TestMethodAttribute(string callerFilePath, int callerLineNumber) - the string is NOT a display name.
        [TestMethod("Priced item")]
        [DataRow(1, "a")]
        [DataRow(2, "b", DisplayName = "Row display name")]
        public void PricedItem(int qty, string sku) { _ = qty; _ = sku; }

        [TestMethod(DisplayName = "Priced named")]
        [DataRow(1, "a")]
        [DataRow(2, "b", DisplayName = "Row display name 2")]
        public void PricedItemNamed(int qty, string sku) { _ = qty; _ = sku; }
    }
}
