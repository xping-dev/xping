// Added by `xping fingerprint add --attribute`. Xping finds [TestFingerprint("…")] by name,
// so this class only has to compile; keep it, and don't make it [Conditional].
namespace Xping
{
    [System.AttributeUsage(System.AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    internal sealed class TestFingerprintAttribute : System.Attribute
    {
        public TestFingerprintAttribute(string value) { Value = value; }

        public string Value { get; private set; }
    }
}
