// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.History.Verification;

namespace Xping.History.Tests.Verification;

public sealed class HistoryBlobIdTests
{
    [Theory]
    [InlineData(HistoryBlobId.Sha1, "", "e69de29bb2d1d6434b8b29ae775ad8c2e48c5391")]
    [InlineData(HistoryBlobId.Sha1, "hello\n", "ce013625030ba8dba906f756967f9e9ca394464a")]
    [InlineData(HistoryBlobId.Sha256, "", "473a0f4c3be8a93681a267e3b1e9a7dcda1185436fe141f7749120a303721813")]
    public void BlobIdsAreGitsOwn(string objectFormat, string content, string expected) =>
        Assert.Equal(expected, HistoryBlobId.Compute(System.Text.Encoding.UTF8.GetBytes(content), objectFormat));

    [Fact]
    public void AnUnknownObjectFormatIsRefused() =>
        Assert.Throws<ArgumentException>(() => HistoryBlobId.Compute([], "md5"));
}
