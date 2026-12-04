using Xunit;

namespace Acme.Skips.Tests
{
    public class CommentedTests
    {
        // A `//` run with uncommented blank lines in it, as VS Code leaves them.
        // [Fact]
        // public void BlankLinesInside()
        // {
        //     var order = Order.Sample();

        //     Assert.Equal(3, order.Lines.Count);
        // }

        // [Fact]
        // public void CommentedBlankLines()
        // {
        //     var order = Order.Sample();
        //
        //     Assert.Equal(3, order.Lines.Count);
        // }

        // TODO: re-enable after #123
        // [Fact]
        // public void ProseAbove()
        // {
        //     Assert.True(Order.Sample().IsValid);
        // }

        // xping:ignore XP003: moved to the integration suite
        // [Fact]
        // public void SuppressedAbove()
        // {
        //     Assert.True(Order.Sample().IsValid);
        // }

        // // xping:fp 5d1c0a52-commented-marker
        // [Fact]
        // public void CommentedMarker()
        // {
        //     Assert.True(Order.Sample().IsPaid);
        // }

        /*
        [Fact]
        public void BlockComment()
        {
            Assert.True(Order.Sample().IsShipped);
        }
        */

        // [Xunit.Fact]
        // public void QualifiedAttribute()
        // {
        //     Assert.NotNull(Order.Sample());
        // }

        //// xping:fp 8e2f41c0-quadruple
        // [Fact]
        // public void QuadrupleSlashMarker()
        // {
        //     Assert.NotNull(Order.Sample().Customer);
        // }

        /// <summary>Checks the total.</summary>
        // [Fact]
        // public void DocCommentAbove()
        // {
        //     Assert.Equal(51.43m, Order.Sample().Total);
        // }

        // The old copy next to the test that replaced it is not a second test.
        // [Fact]
        // public void CopiedNextToLive()
        // {
        //     Assert.Equal(1, Order.Sample().Version);
        // }

        [Fact]
        public void CopiedNextToLive()
        {
            Assert.Equal(2, Order.Sample().Version);
        }

        // Its closing brace was deleted: it doesn't parse, so it reads as deleted.
        // [Fact]
        // public void HalfCommented()
        // {
        //     var order = Order.Sample();
        //     Assert.True(order.IsValid);

        [Fact]
        public void StatementsInside()
        {
            var order = Order.Sample();
            // [Fact]
            // public void NotATest()
            // {
            // }
            // Assert.Equal(3, order.Lines.Count);
            Assert.NotNull(order);
        }

        // [Fact]
        public void AttributeOnlyCommented()
        {
            Assert.True(Order.Sample().IsValid);
        }

        // xping:ignore XP003: retired
        // [Fact]
        // public void RetiredAboveLive()
        // {
        //     Assert.True(Order.Sample().IsValid);
        // }
        [Fact]
        public void LiveBelowRetired()
        {
            Assert.True(Order.Sample().IsPaid);
        }
    }

    // public class WholeClassTests
    // {
    //     [Fact]
    //     public void First()
    //     {
    //         Assert.True(Order.Sample().IsValid);
    //     }
    //
    //     [Theory]
    //     [InlineData(1)]
    //     public void Second(int count)
    //     {
    //         Assert.True(count > 0);
    //     }
    // }
}

// using Xunit;
//
// namespace Acme.Gone.Tests;
//
// public class GoneTests
// {
//     [Fact]
//     public void StillGone()
//     {
//         Assert.True(Order.Sample().IsValid);
//     }
// }
