using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Tools.Tests
{
    public abstract class LexerTestsBase
    {
        /// <summary>
        /// Every lexer skips whitespace.
        /// </summary>
        // xping:fp 00000000-0000-4000-8000-000000000001
        [TestMethod]
        public void SkipsWhitespace()
        {
        }
    }

    [TestClass]
    public class LexerTests : LexerTestsBase
    {
        // xping:fp 00000000-0000-4000-8000-000000000002
        [TestMethod]
        [Timeout(500)]
        public void ReadsNumber()
        {
        }
    }

    public class LooseTests
    {
        // xping:fp 00000000-0000-4000-8000-000000000003
        [TestMethod]
        public void HasNoTestClass()
        {
        }
    }
}
