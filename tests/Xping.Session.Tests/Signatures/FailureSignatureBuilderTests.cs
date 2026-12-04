// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Diagnostics;
using Xping.Session.Diagnostics.Dialects;
using Xping.Session.Models.Executions;
using Xping.Session.Signatures;

namespace Xping.Session.Tests.Signatures;

public sealed class FailureSignatureBuilderTests
{
    public static TheoryData<string> Cases() => [.. SignatureSamples.Cases().Select(c => c.Name)];

    public static TheoryData<string> EqualPairs() => [.. SignatureSamples.Pairs().Equal.Select(p => p.Name)];

    public static TheoryData<string> DifferentPairs() => [.. SignatureSamples.Pairs().Different.Select(p => p.Name)];

    [Theory]
    [MemberData(nameof(Cases))]
    public void EverySignatureFixtureHashesAsExpected(string fixture)
    {
        SignatureCase sample = SignatureSamples.Cases().Single(c => c.Name == fixture);
        SignatureComputation result = sample.Input.Compute();

        if (sample.Expected is null)
        {
            Assert.Null(result.Signature);
            return;
        }

        Assert.NotNull(result.Signature);
        Assert.Equal(sample.Expected.Dialect, result.Signature.Dialect);
        Assert.Equal(sample.Expected.Quality, result.Signature.Quality);
        Assert.Equal(sample.Expected.Frames, result.Frames);
        Assert.Equal(sample.Expected.Hash, result.Signature.Hash);
        Assert.Equal(FailureSignatureBuilder.Version, result.Signature.Version);
    }

    // Computed outside .NET (Python hashlib) from the canonical string written out by hand, so the
    // fixtures above are not only self-consistent: US = U+001F, RS = U+001E.
    [Theory]
    [InlineData("none/separator-in-message", "none\u001fSystem.Exception\u001ffieldseparatedrecord\u001f", "ba8a4be8f4eeaf16")]
    [InlineData("dotnet/localized-at", "dotnet\u001fSystem.InvalidOperationException\u001forder has no lines.\u001fShop.Cart.Total(Order order)", "9bed9e1d1c22c90d")]
    [InlineData("jvm/junit5-surefire", "jvm\u001forg.opentest4j.AssertionFailedError\u001fexpected: <<num>> but was: <<num>>\u001fcom.acme.shop.CartTest.totalIncludesTax", "9e5ef4c28e678580")]
    public void TheHashMatchesAnIndependentImplementation(string fixture, string canonical, string hash)
    {
        SignatureComputation result = SignatureSamples.Cases().Single(c => c.Name == fixture).Input.Compute();

        Assert.Equal(canonical, result.Canonical);
        Assert.Equal(hash, result.Signature!.Hash);
    }

    [Theory]
    [MemberData(nameof(EqualPairs))]
    public void EquivalentFailuresShareASignature(string pair)
    {
        (_, SignatureInput a, SignatureInput b) = SignatureSamples.Pairs().Equal.Single(p => p.Name == pair);

        Assert.Equal(a.Sign()!.Hash, b.Sign()!.Hash);
    }

    [Theory]
    [MemberData(nameof(DifferentPairs))]
    public void DifferentFailuresGetDifferentSignatures(string pair)
    {
        (_, SignatureInput a, SignatureInput b) = SignatureSamples.Pairs().Different.Single(p => p.Name == pair);

        Assert.NotEqual(a.Sign()!.Hash, b.Sign()!.Hash);
    }

    [Theory]
    [InlineData("dotnet", SignatureDialect.DotNet)]
    [InlineData("jvm", SignatureDialect.Jvm)]
    [InlineData("python", SignatureDialect.Python)]
    [InlineData("javascript", SignatureDialect.JavaScript)]
    [InlineData("go", SignatureDialect.Go)]
    public void EachDialectIsRecognizedFromItsOwnTrace(string folder, SignatureDialect dialect)
    {
        List<SignatureCase> cases = [.. SignatureSamples.In(folder)];

        Assert.NotEmpty(cases);
        Assert.All(cases, c => Assert.Equal(dialect, c.Input.Sign()!.Dialect));
    }

    [Theory]
    [InlineData("\tat com.acme.shop.CartTest.totalIncludesTax(CartTest.java:27)", SignatureDialect.Jvm)]
    [InlineData("\tat java.base/jdk.internal.reflect.NativeMethodAccessorImpl.invoke0(Native Method)", SignatureDialect.Jvm)]
    [InlineData("\tat com.acme.shop.CartTest$$Lambda/0x00007f8c3c0a1234.accept(Unknown Source)", SignatureDialect.Jvm)]
    [InlineData("    at Object.<anonymous> (/src/cart.test.js:12:26)", SignatureDialect.JavaScript)]
    [InlineData("    at loadCart (/src/cart.js:7:26)", SignatureDialect.JavaScript)]
    [InlineData("    at async /src/cart.test.js:8:5", SignatureDialect.JavaScript)]
    [InlineData("   at Shop.Cart.Total(Order order) in /src/Shop/Cart.cs:line 12", SignatureDialect.DotNet)]
    [InlineData("    return self.payments.refund(order.payment_id)", SignatureDialect.None)]
    [InlineData("    self.assertEqual(self.service.total(order), Decimal(\"11.00\"))", SignatureDialect.None)]
    [InlineData(">       assert service.total(order) == Decimal(\"11.00\")", SignatureDialect.None)]
    [InlineData("    in_stock = inventory.count(sku)", SignatureDialect.None)]
    [InlineData("E       KeyError: 'SAVE10'", SignatureDialect.None)]
    [InlineData("Expected MyApp.Order.Total(x) to be 42", SignatureDialect.None)]
    [InlineData("example.com/shop/checkout.TestPlaceWithoutACart(0x400008a8c0?)", SignatureDialect.Go)]
    [InlineData("example.com/shop/cart.(*Cart).Total(...)", SignatureDialect.Go)]
    [InlineData("testing.tRunner.func1.2({0x14a260, 0x2a8910})", SignatureDialect.Go)]
    [InlineData("    cart_test.go:22: Total() = 41, want 42", SignatureDialect.Go)]
    [InlineData("cart.total()", SignatureDialect.None)]
    [InlineData("service.cancel({\"id\": 7, \"payment_id\": \"pay_8812\"})", SignatureDialect.None)]
    [InlineData("main.main()", SignatureDialect.None)]
    [InlineData("\t/home/runner/work/acme/acme/cart/cart.go:17", SignatureDialect.None)]
    [InlineData("goroutine 19 [running]:", SignatureDialect.None)]
    public void NoDialectReadsAnotherLanguagesLines(string line, SignatureDialect own)
    {
        ArgumentNullException.ThrowIfNull(line);

        Assert.All(
            StackFrameExtractor.Readers,
            r => Assert.Equal(r.Dialect == own, r.IsFrame(line.Trim())));
    }

    [Fact]
    public void AddingADialectChangesNoExistingFixture()
    {
        // Every fixture's lines are claimed by its own dialect's reader only, so a new reader added
        // to StackFrameExtractor.Readers is checked against every existing fixture: one that claimed
        // a fixture's line could move it to another dialect. The hashes are pinned by
        // EverySignatureFixtureHashesAsExpected.
        foreach (SignatureCase sample in SignatureSamples.Cases())
        {
            string? trace = sample.Input.StackTrace;
            if (trace is null)
                continue;

            SignatureDialect own = sample.Expected?.Dialect ?? SignatureDialect.None;
            foreach (string line in trace.Split('\n', '\r').Select(l => l.Trim()).Where(l => l.Length > 0))
            {
                foreach (FrameReader reader in StackFrameExtractor.Readers.Where(r => r.Dialect != own))
                    Assert.False(reader.IsFrame(line), $"{sample.Name}: {reader.Dialect} claims \"{line}\"");
            }
        }
    }

    [Theory]
    [InlineData("none/ruby-backtrace")]
    public void ATraceInAnUnknownLanguageGivesNoneAndDegraded(string fixture)
    {
        FailureSignature signature = SignatureSamples.Cases().Single(c => c.Name == fixture).Input.Sign()!;

        Assert.Equal(SignatureDialect.None, signature.Dialect);
        Assert.Equal(SignatureQuality.Degraded, signature.Quality);
    }

    [Fact]
    public void EveryLocalizedFrameWordIsRecognized()
    {
        // One fixture per word the spec lists; all are the same failure.
        List<SignatureCase> localized = [.. SignatureSamples.In("dotnet").Where(c => c.Name.StartsWith("dotnet/localized-", StringComparison.Ordinal))];

        Assert.Equal(14, localized.Count);
        Assert.All(localized, c =>
        {
            SignatureComputation result = c.Input.Compute();
            Assert.Equal(["Shop.Cart.Total(Order order)"], result.Frames);
            Assert.Equal(SignatureQuality.Full, result.Signature!.Quality);
        });
        Assert.Single(localized.Select(c => c.Input.Sign()!.Hash).Distinct());
    }

    [Theory]
    [InlineData(
        "  File \"{0}/shop/billing/orders.py\", line 9, in cancel",
        "/home/runner/work/shop/shop", "/builds/acme/shop", "D:\\a\\1\\s")]
    [InlineData(
        "    at loadCart ({0}/packages/cart/src/cart.js:7:26)",
        "/home/runner/work/shop/shop", "/builds/acme/shop", "D:\\a\\1\\s")]
    public void TheCheckoutLocationDoesntChangeTheHash(string frame, params string[] roots)
    {
        string Trace(string root) => string.Format(System.Globalization.CultureInfo.InvariantCulture, frame, root);

        // With the root known the path is repo-relative; without it only the last three segments are
        // kept, which hides the checkout for a file at least three directories deep (as here).
        // Either way, three checkouts on three providers give one hash.
        Assert.Single(roots.Select(r => FailureSignatureBuilder.Build(TestOutcome.Failed, "E", "boom", Trace(r), repositoryRoot: r)!.Hash).Distinct());
        Assert.Single(roots.Select(r => FailureSignatureBuilder.Build(TestOutcome.Failed, "E", "boom", Trace(r))!.Hash).Distinct());
    }

    [Fact]
    public void WithoutARootAShallowPathKeepsPartOfTheCheckout()
    {
        // The known limit of the tail rule: "D:\a\1\s\src\cart.js" keeps "s/src/cart.js". Callers
        // that know the checkout root pass it.
        SignatureComputation result = FailureSignatureBuilder.Compute(
            TestOutcome.Failed, "E", "boom", "    at total (D:\\a\\1\\s\\src\\cart.js:3:9)");

        Assert.Equal(["s/src/cart.js:total"], result.Frames);
    }

    [Fact]
    public void APathUnderTheRepositoryRootIsMadeRepoRelative()
    {
        SignatureComputation result = FailureSignatureBuilder.Compute(
            TestOutcome.Failed, "E", "boom", "    at total (/home/runner/work/shop/shop/packages/cart/src/total.js:3:9)", repositoryRoot: "/home/runner/work/shop/shop/");

        Assert.Equal(["packages/cart/src/total.js:total"], result.Frames);
    }

    [Fact]
    public void SeparatorCharactersInAMessageDontChangeTheCanonicalForm()
    {
        SignatureComputation separated = FailureSignatureBuilder.Compute(
            TestOutcome.Failed, "System.Exception", "field\u001fseparated\u001erecord", null);
        SignatureComputation plain = FailureSignatureBuilder.Compute(
            TestOutcome.Failed, "System.Exception", "fieldseparatedrecord", null);

        Assert.Equal(plain.Canonical, separated.Canonical);
        Assert.Equal(3, separated.Canonical!.Count(c => c == '\u001f'));
    }

    [Fact]
    public void SeparatorCharactersInAFrameOrTypeAreRemovedToo()
    {
        SignatureComputation result = FailureSignatureBuilder.Compute(
            TestOutcome.Failed, "Sys\u001etem.Exception", "boom", "   at My\u001fApp.Orders.Place()");

        Assert.Equal("dotnet\u001fSystem.Exception\u001fboom\u001fMyApp.Orders.Place()", result.Canonical);
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("  ", "", null)]
    [InlineData(null, "   ", "\n\n")]
    [InlineData(null, null, "this is not a stack trace")]
    public void AFailureWithNothingToSignHasNoSignature(string? type, string? message, string? trace)
    {
        Assert.Null(FailureSignatureBuilder.Build(TestOutcome.Failed, type, message, trace));
        Assert.Null(FailureSignatureBuilder.Build(TestOutcome.Timeout, type, message, trace));
    }

    [Fact]
    public void ATimeoutIsSignedApartFromTheSameFailure() =>
        Assert.NotEqual(
            FailureSignatureBuilder.Build(TestOutcome.Failed, "System.Exception", "boom", null)!.Hash,
            FailureSignatureBuilder.Build(TestOutcome.Timeout, "System.Exception", "boom", null)!.Hash);

    [Fact]
    public void TheSignatureCopiesTheTrimmedTypeAndTheSite()
    {
        FailureSignature signature = FailureSignatureBuilder.Build(
            TestOutcome.Failed, "  System.Exception ", "boom", null, FailureSite.FixtureSetup)!;

        Assert.Equal("System.Exception", signature.ExceptionType);
        Assert.Equal(FailureSite.FixtureSetup, signature.Site);
    }

    [Fact]
    public void AMessageAloneIsSignedWithoutAType()
    {
        // NUnit records no exception type for an assertion failure.
        FailureSignature? signature = FailureSignatureBuilder.Build(TestOutcome.Failed, null, "  Expected: 42\n  But was:  41\n", null);

        Assert.NotNull(signature);
        Assert.Null(signature.ExceptionType);
        Assert.Equal(SignatureDialect.None, signature.Dialect);
    }

    // Kotlin 2.2.21 on JDK 21: a lambda passed to a function, and one nested in an inlined forEach.
    [Theory]
    [InlineData("\tat com.acme.shop.CartTest.checkout_fails_on_empty_cart$lambda$0(CartTest.kt:8)")]
    [InlineData("\tat com.acme.shop.CartTest.checkout_fails_on_empty_cart$lambda$0$0(CartTest.kt:10)")]
    public void AKotlinLambdaIsReadAsTheFunctionItIsDeclaredIn(string frame)
    {
        SignatureComputation result = FailureSignatureBuilder.Compute(
            TestOutcome.Failed, "java.lang.IllegalStateException", "cart is empty", frame);

        Assert.Equal(["com.acme.shop.CartTest.checkout_fails_on_empty_cart"], result.Frames);
    }

    [Theory]
    [InlineData("example.com/shop/cart.TestPricedItem.func1(0x4000003880?)", "example.com/shop/cart.TestPricedItem")]
    [InlineData("example.com/shop/cart.TestPricedItem.func1.2()", "example.com/shop/cart.TestPricedItem")]
    [InlineData("example.com/shop/cart.(*Cart).Total.gowrap1()", "example.com/shop/cart.(*Cart).Total")]
    public void AGoClosureIsReadAsTheFunctionItIsDeclaredIn(string line, string read)
    {
        SignatureComputation result = FailureSignatureBuilder.Compute(TestOutcome.Failed, null, "boom", line);

        Assert.Equal([read], result.Frames);
    }

    [Fact]
    public void AJvmCauseChainIsReadOnlyUpToCausedBy()
    {
        SignatureComputation result = SignatureSamples.Cases().Single(c => c.Name == "jvm/caused-by").Input.Compute();

        Assert.DoesNotContain(result.Frames, f => f.Contains("Pool", StringComparison.Ordinal));
    }
}
