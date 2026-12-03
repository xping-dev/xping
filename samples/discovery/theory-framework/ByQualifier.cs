namespace Acme.Discovery.Theories;

public class ByQualifier
{
    [NUnit.Framework.Theory]
    public void IsNUnit(int value) { }

    // The qualifier is the attribute's own signal, not the file's.
    [Theory]
    public void BareIsXUnit(int value) { }
}
