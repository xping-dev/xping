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
        act.Should().CompleteWithin(250.Milliseconds());
    }

    [Fact]
    public async Task CompletesWithinAsync()
    {
        Func<Task> act = () => SearchIndex.RebuildAsync();
        await act.Should().CompleteWithinAsync(TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public void CompletesIn()
    {
        Should.CompleteIn(() => SearchIndex.Rebuild(), TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public void CompletesInWithAMessage()
    {
        Should.CompleteIn(() => SearchIndex.Rebuild(), TimeSpan.FromSeconds(1), "the index is small");
    }
}
