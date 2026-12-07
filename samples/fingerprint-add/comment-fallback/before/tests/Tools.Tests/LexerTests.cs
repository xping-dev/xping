using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Tools.Tests
{
    public abstract class LexerTestsBase
    {
        /// <summary>
        /// Every lexer skips whitespace.
        /// </summary>
        [TestMethod]
        public void SkipsWhitespace()
        {
        }
    }

    [TestClass]
    public class LexerTests : LexerTestsBase
    {
        [TestMethod]
        [Timeout(500)]
        public void ReadsNumber()
        {
        }
    }

    public class LooseTests
    {
        [TestMethod]
        public void HasNoTestClass()
        {
        }
    }
}
