// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.DependencyInjection;
using Xping.Cli.Hosting;

namespace Xping.Cli.Tests.Hosting;

public sealed class ServiceCollectionExtensionsTests
{
    [Fact]
    public void EveryRegisteredServiceCanBeBuilt()
    {
        // ValidateOnBuild throws if any registration can't be constructed.
        using ServiceProvider provider = new ServiceCollection()
            .AddLogging()
            .AddXpingCliServices(TextWriter.Null, TextWriter.Null, TextReader.Null, Terminals.All(false))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
