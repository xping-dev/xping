// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Analyzers.CSharp.Tests.DeclaredTypes;

/// <summary>Spec 018 §5.2: the types a C# production file declares.</summary>
public sealed class CSharpDeclaredTypeReaderTests
{
    [Fact]
    public void ReadsCSharp() => Assert.Equal(["csharp"], new CSharpDeclaredTypeReader().Languages);

    [Fact]
    public void ClassesStructsRecordsAndInterfacesAreListed()
    {
        IReadOnlyList<string> types = Read("""
            namespace Acme;
            public class FeeCalculator { }
            public struct Money { }
            public record Order(int Id);
            public record class Invoice(int Id);
            public record struct Point(int X, int Y);
            public interface IClock { }
            """);

        Assert.Equal(["FeeCalculator", "IClock", "Invoice", "Money", "Order", "Point"], types);
    }

    [Fact]
    public void EnumsAndDelegatesAreNot()
    {
        IReadOnlyList<string> types = Read("""
            public enum Currency { Eur, Usd }
            public delegate void Changed(int value);
            public class Wallet { }
            """);

        Assert.Equal(["Wallet"], types);
    }

    [Fact]
    public void NestedTypesAreListed()
    {
        IReadOnlyList<string> types = Read("""
            public class Cache<TKey>
            {
                private sealed class Entry
                {
                    public struct Slot { }
                }

                public interface IEvictor { }
            }
            """);

        Assert.Equal(["Cache", "Entry", "IEvictor", "Slot"], types);
    }

    [Fact]
    public void TypeParametersAreDropped()
    {
        IReadOnlyList<string> types = Read("""
            public class Repository<T> { }
            public class Repository<TKey, TValue> { }
            public interface IStore<in T> { }
            """);

        Assert.Equal(["IStore", "Repository"], types);
    }

    [Fact]
    public void TypesUnderIfAreReadFromBothTrees()
    {
        IReadOnlyList<string> types = Read("""
            #if NET8_0_OR_GREATER
            public class ModernClock { }
            #else
            public class LegacyClock { }
            #endif
            public class Shared { }
            """);

        Assert.Equal(["LegacyClock", "ModernClock", "Shared"], types);
    }

    [Fact]
    public void AFileWithSyntaxErrorsStillListsItsTypes()
    {
        IReadOnlyList<string> types = Read("""
            public class FeeCalculator
            {
                public decimal Fee( => 1m;
            }
            public class Broken {
            """);

        Assert.Equal(["Broken", "FeeCalculator"], types);
    }

    [Fact]
    public void AnEmptyFileDeclaresNothing() => Assert.Empty(Read(string.Empty));

    [Fact]
    public void CancellationPropagates()
    {
        using CancellationTokenSource cts = new();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(
            () => new CSharpDeclaredTypeReader().Read("class A { }", cts.Token));
    }

    private static IReadOnlyList<string> Read(string text) =>
        new CSharpDeclaredTypeReader().Read(text, TestContext.Current.CancellationToken);
}
