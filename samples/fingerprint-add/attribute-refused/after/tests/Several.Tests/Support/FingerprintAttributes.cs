namespace Several.Tests.Alpha
{
    internal sealed class TestFingerprintAttribute : System.Attribute
    {
        public TestFingerprintAttribute(string value) { Value = value; }

        public string Value { get; }
    }
}

namespace Several.Tests.Beta
{
    internal sealed class XpingFingerprintAttribute : System.Attribute
    {
        public XpingFingerprintAttribute(string value) { Value = value; }

        public string Value { get; }
    }
}
