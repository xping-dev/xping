// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Store;

namespace Xping.Session.Tests.Store;

public sealed class LocalStoreOptionsTests
{
    [Fact]
    public void DefaultsKeepFiftyRunsOneHundredMegabytesAndThirtyDays()
    {
        var options = new LocalStoreOptions();

        Assert.Equal(50, options.MaxRuns);
        Assert.Equal(100L * 1024 * 1024, options.MaxBytes);
        Assert.Equal(TimeSpan.FromDays(30), options.MaxAge);
    }
}
