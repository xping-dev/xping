namespace Xping
{
    // Two arguments: [TestFingerprint("…")] wouldn't compile against it, and a second class of
    // this name would be CS0101.
    [System.AttributeUsage(System.AttributeTargets.Method)]
    internal sealed class TestFingerprintAttribute : System.Attribute
    {
        public TestFingerprintAttribute(string value, string owner)
        {
            Value = value;
            Owner = owner;
        }

        public string Value { get; }

        public string Owner { get; }
    }
}
