using System;

namespace Acme.Testing.NoBase
{
    public class TestFingerprint
    {
        public TestFingerprint(string value)
        {
        }
    }
}

namespace Acme.Testing.TwoArguments
{
    public sealed class XpingFingerprintAttribute : Attribute
    {
        public XpingFingerprintAttribute(string value, string reason)
        {
        }
    }
}

namespace Acme.Testing.ClassesOnly
{
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class TestFingerprintAttribute : Attribute
    {
        public TestFingerprintAttribute(string value)
        {
        }
    }
}
