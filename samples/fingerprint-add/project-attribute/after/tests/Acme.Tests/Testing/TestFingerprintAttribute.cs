using System;

namespace Acme.Testing
{
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class TestFingerprintAttribute : Attribute
    {
        public TestFingerprintAttribute(string value)
        {
            Value = value;
        }

        public string Value { get; }
    }
}
