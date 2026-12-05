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
        public void SeveralLists(int value)
        {
        }

        [Fact] public void OneLine() { }

        [Fact]
#if NET8_0
        [Trait("Target", "net8")]
#endif
        public void AttributeUnderIf()
        {
        }

        [Fact]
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

    public class InlineClass { [Fact] public void Inline() { } }

	public class TabbedAttributeTests
	{
		[Fact]
		public void Tabbed()
		{
		}
	}
}
