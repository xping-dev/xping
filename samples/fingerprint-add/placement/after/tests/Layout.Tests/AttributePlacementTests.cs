using Xping.Sdk;
using Xunit;

namespace Layout.Tests
{
    public class AttributePlacementTests
    {
        [Fact]
        [XpingFingerprint("4b7d1e9a-6c2f-4a35-8e0b-d3f5a7c9e1b2")]
        public void Source()
        {
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [XpingFingerprint("00000000-0000-4000-8000-000000000001")]
        public void SeveralLists(int value)
        {
        }

        [Fact] [XpingFingerprint("00000000-0000-4000-8000-000000000002")] public void OneLine() { }

        [Fact]
#if NET8_0
        [Trait("Target", "net8")]
#endif
        [XpingFingerprint("00000000-0000-4000-8000-000000000003")]
        public void AttributeUnderIf()
        {
        }

        [Fact]
        [XpingFingerprint("00000000-0000-4000-8000-000000000004")]
        void NoModifiers()
        {
        }

        [Fact]
        public
#if NET8_0
        static
#endif
        void DirectiveBeforeName()
        {
        }
    }

    public class InlineClass { [Fact] [XpingFingerprint("00000000-0000-4000-8000-000000000005")] public void Inline() { } }

	public class TabbedAttributeTests
	{
		[Fact]
		[XpingFingerprint("00000000-0000-4000-8000-000000000006")]
		public void Tabbed()
		{
		}
	}
}
