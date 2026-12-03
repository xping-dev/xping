using Xunit;

namespace Acme.Discovery.Preprocessor;

// No real build defines both symbols, but the all-symbols tree does: two base lists don't parse,
// so the file is not analyzed (Spec 012 §3.1).
public class FrameworkTests
#if NET48
    : IDisposable
#endif
#if NET8_0
    : IAsyncDisposable
#endif
{
    [Fact]
    public void Runs() { }
}
