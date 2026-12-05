using Xping.Sdk;
using Xunit;

namespace Enc.Tests;

public class NoFinalLineEndTests
{
    [Fact]
    [XpingFingerprint("5e6d7c8b-9a0f-4e1d-8c2b-3a4f5e6d7c8b")]
    public void Source() { }

    [Fact]
    public void Last() { } }