using Xunit;

namespace Layout.Tests
{
    public class CommentPlacementTests
    {
        // xping:fp 00000000-0000-4000-8000-000000000007
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void SeveralLists(int value)
        {
        }

        // xping:fp 00000000-0000-4000-8000-000000000008
        [Fact] public void OneLine() { }

        [Fact]
#if NET8_0
        [Trait("Target", "net8")]
#endif
        // xping:fp 00000000-0000-4000-8000-000000000009
        public void AttributeUnderIf()
        {
        }

        // xping:fp 00000000-0000-4000-8000-000000000010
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

    public class OneLineClass { [Fact] public void NoPlace() { } }

	public class TabTests
	{
		// xping:fp 00000000-0000-4000-8000-000000000011
		[Fact]
		public void Tabbed()
		{
		}
	}
}
