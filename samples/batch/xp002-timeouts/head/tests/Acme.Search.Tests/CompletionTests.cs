using System;
using System.Threading.Tasks;
using FluentAssertions;
using FluentAssertions.Extensions;
using Shouldly;
using Xunit;

namespace Acme.Search.Tests;

public class CompletionTests
{
    [Fact]
    public void CompletesWithin()
    {
        Action act = () => SearchIndex.Rebuild();
        act.Should().CompleteWithin(2.Seconds());
    }

    [Fact]
    public async Task CompletesWithinAsync()
    {
        Func<Task> act = () => SearchIndex.RebuildAsync();
        await act.Should().CompleteWithinAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void CompletesIn()
    {
        Should.CompleteIn(() => SearchIndex.Rebuild(), TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void CompletesInWithAMessage()
    {
        SearchIndex.Rebuild();
    }
}
