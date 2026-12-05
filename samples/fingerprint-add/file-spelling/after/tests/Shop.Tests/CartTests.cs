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
        [XpingFingerprint("00000000-0000-4000-8000-000000000001")]
        public void RemovesItem()
        {
        }
    }

    public class CheckoutTests
    {
        [Theory]
        [InlineData(10)]
        [XpingFingerprint("00000000-0000-4000-8000-000000000002")]
        public void Pays(int amount)
        {
        }
    }
}

namespace Shop.Tests.Legacy
{
    public class OldCartTests
    {
        // xping:fp 00000000-0000-4000-8000-000000000003
        [Fact]
        public void Empties()
        {
        }
    }
}
