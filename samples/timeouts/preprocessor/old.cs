using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Acme.Imports.Tests;

public class ImportTests
{
    [Fact]
    public async Task ImportsOnEveryTarget()
    {
#if NET8_0_OR_GREATER
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
#else
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
#endif
        await Importer.ImportAsync(cts.Token);
    }
}
