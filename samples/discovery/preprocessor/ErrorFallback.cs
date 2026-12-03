#if NET8_0_OR_GREATER
using Xunit;
#else
#error Unsupported framework
#endif

namespace Acme.Discovery.Preprocessor;

// The #error is active in the no-symbols tree; it is not a syntax error, so the file is analyzed.
public class FallbackTests
{
    [Fact]
    public void StillFound() { }
}
