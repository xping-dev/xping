using Xunit;

namespace Acme.Discovery.XUnit;

public class AttributeTests
{
    [Fact]
    public void PlainFact() { }

    [Theory]
    [InlineData(1)]
    public void PlainTheory(int value) { }

    [Xunit.Fact]
    public void QualifiedFact() { }

    [global::Xunit.FactAttribute]
    public void GlobalSuffixedFact() { }

    [FactAttribute]
    public void SuffixedFact() { }

    [SkippableFact]
    public void Skippable() { }

    [SkippableTheory]
    [InlineData(1)]
    public void SkippableData(int value) { }

    [RetryFact]
    public void Retry() { }

    [RetryTheory]
    [InlineData(1)]
    public void RetryData(int value) { }

    [StaFact]
    public void Sta() { }

    [StaTheory]
    [InlineData(1)]
    public void StaData(int value) { }

    [WpfFact]
    public void Wpf() { }

    [WpfTheory]
    [InlineData(1)]
    public void WpfData(int value) { }

    [UIFact]
    public void UI() { }

    [UITheory]
    [InlineData(1)]
    public void UIData(int value) { }

    [CulturedFact]
    public void Cultured() { }

    [CulturedTheory]
    [InlineData(1)]
    public void CulturedData(int value) { }

    // A project's own attribute deriving from FactAttribute: its base is out of sight.
    [IntegrationTest]
    public void CustomAttribute() { }

    [Trait("Category", "Unit")]
    public void TraitOnly() { }

    public void Helper() { }
}

public struct FactInAStruct
{
    [Fact]
    public void NotATest() { }
}

public record struct FactInARecordStruct
{
    [Fact]
    public void NotATest() { }
}

public interface IFacts
{
    [Fact]
    void NotATest();
}
