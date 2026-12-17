// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Capture;
using Xping.Cli.Hosting;

namespace Xping.Cli.Tests.Capture;

public sealed class CaptureSignalsTests
{
    [Fact]
    public void CaptureOutlivesCtrlC()
    {
        using CancellationTokenSource cancellation = new();
        CancelKeyHandler keys = new(cancellation);
        List<int> received = [];
        SystemCaptureSignals signals = new(keys);

        using (keys.EnterCooperative())
        {
            using (signals.Listen(received.Add))
            {
                Assert.True(keys.OnCancelKeyPress());
                Assert.True(keys.OnCancelKeyPress());
            }

            Assert.False(cancellation.IsCancellationRequested);

            // Windows forwards nothing (the console delivers it); it tells the pipeline.
            Assert.Equal(OperatingSystem.IsWindows() ? [Signals.Interrupt, Signals.Interrupt] : [], received);

            // Released: Ctrl+C cancels again.
            Assert.True(keys.OnCancelKeyPress());
            Assert.True(cancellation.IsCancellationRequested);
        }
    }
}
