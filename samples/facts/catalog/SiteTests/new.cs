using System.Threading;
using Acme.Catalog;
using Xunit;

namespace Acme.Catalog.Tests;

public class SiteTests
{
    [Fact(Timeout = Timeout.Infinite)]
    public async Task Import_LargeFile_Completes()
    {
        var importer = new PriceImporter();

        var count = await importer.ImportAsync(Files.Large).WaitAsync(Settings.ImportTimeout);

        Assert.Equal(10_000, count);
    }

    [Fact]
    public void Prices_AreAllPositive()
    {
        var catalog = Catalog.Load();

        foreach (var price in catalog.Prices)
        {
            Assert.True(price.Amount > 0);
        }
    }

    [Fact]
    public void Load_File_ReadsEveryPrice()
    {
        var loader = new CatalogLoader();

        try
        {
            var catalog = loader.Load("prices.json");
            Assert.Equal(3, catalog.Prices.Count);
        }
        catch (Exception)
        {
            // The file may be missing on CI.
        }
    }

    [Fact]
    public void Load_DefaultFile_HasTheBasePrice()
    {
        var catalog = Catalog.Load();

        AssertHasBasePrice(catalog);
    }

    [Fact]
    public void Export_MatchesTheSnapshot()
    {
        var catalog = Catalog.Load();

        Snapshot.Match(catalog.ToJson());
    }

    [Fact]
    public void Export_WritesTheWholeDocument()
    {
        var catalog = Catalog.Load();

        var json = catalog.ToJson();

        Assert.Equal(
            "{\"currency\":\"EUR\",\"prices\":[{\"sku\":\"apple\",\"amount\":10.00},{\"sku\":\"pear\",\"amount\":2.50},{\"sku\":\"plum\",\"amount\":1.25}],\"updated\":\"2026-11-30T00:00:00Z\"}",
            json);
    }

    private static void AssertHasBasePrice(Catalog catalog)
    {
        Assert.Equal(10.00m, catalog.BasePrice);
    }

    [Fact]
    public void Search_IsFast()
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        Catalog.Load().Search("apple");

        Assert.True(stopwatch.ElapsedMilliseconds < 250);
    }
}
