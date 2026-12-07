using Xunit;

namespace Shop.Tests
{
    using Xping.Sdk;

    public class CartTests
    {
        [Fact]
        [XpingFingerprint("6a1f0c2e-3b4d-4e5f-8a9b-0c1d2e3f4a5b")]
        public void AddsItem()
        {
        }

        [Fact]
        public void RemovesItem()
        {
        }
    }

    public class CheckoutTests
    {
        [Theory]
        [InlineData(10)]
        public void Pays(int amount)
        {
        }
    }
}

namespace Shop.Tests.Legacy
{
    public class OldCartTests
    {
        [Fact]
        public void Empties()
        {
        }
    }
}
