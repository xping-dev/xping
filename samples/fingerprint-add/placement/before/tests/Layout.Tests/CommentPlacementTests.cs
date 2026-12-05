using Xunit;

namespace Layout.Tests
{
    public class CommentPlacementTests
    {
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

    public class OneLineClass { [Fact] public void NoPlace() { } }

	public class TabTests
	{
		[Fact]
		public void Tabbed()
		{
		}
	}
}
