using Xunit;

namespace Acme.Ngp
{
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

    // A test in a class nested in a generic class: Outer`1+Inner.
    public class Outer<T>
    {
        public class Inner
        {
            [Fact]
            public void InGenericOuter() { }
        }
    }

    // Verbatim identifiers lose their @.
    public class @class
    {
        [Fact]
        public void @void() { }
    }

    public class GenericMethods
    {
        // A generic test method is named without its type parameters.
        [Theory]
        [InlineData(1)]
        public void Generic<T>(T value) { _ = value; }
    }

    public record RecordTests
    {
        [Fact]
        public void InRecord() { }
    }
}
