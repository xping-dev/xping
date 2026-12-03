using Xunit;

namespace Acme.Discovery.Theories;

public class XUnitTheories
{
    [Theory]
    [InlineData(1)]
    public void IsXUnit(int value) { }

    // Without any NUnit signal in the file, a bare Theory reads as xUnit.
    [Theory]
    [MemberData(nameof(Values))]
    public void AlsoXUnit(int value) { }

    public static TheoryData<int> Values => [1];
}
