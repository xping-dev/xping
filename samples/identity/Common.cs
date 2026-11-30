// SPDX-License-Identifier: MIT
// Copyright (c) Xping

// Shared helpers linked into every capture project.
using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Acme.Shop.Tests
{
    public enum Color { Red, Green, Blue }

    public sealed class Customer
    {
        public string Name { get; set; } = "Ann";
        public int Id { get; set; } = 7;
    }

    public sealed class CustomerWithToString
    {
        public string Name { get; set; } = "Ann";
        public int Id { get; set; } = 7;
        public override string ToString() => $"Customer({Id}, {Name})";
    }

    public static class Consts
    {
        // 300 characters
        public const string Long300 = "012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789";
        // 400-char shared prefix, differs only in the tail
        public const string LongTailX = "pppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppp_tailX";
        public const string LongTailY = "pppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppppp_tailY";
        public static readonly int[] Ints3 = { 1, 2, 3 };
        public static readonly int[] Ints30 = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30 };
        public static readonly DateTime Date = new DateTime(2024, 1, 15, 10, 30, 0, DateTimeKind.Unspecified);
        public static readonly Guid Id = new Guid("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
    }

    internal static class CultureInit
    {
        // Set CAPTURE_DE=1 to force de-DE inside the test assembly.
        [ModuleInitializer]
        internal static void Init()
        {
            if (Environment.GetEnvironmentVariable("CAPTURE_DE") == "1")
            {
                var de = new CultureInfo("de-DE");
                CultureInfo.DefaultThreadCurrentCulture = de;
                CultureInfo.DefaultThreadCurrentUICulture = de;
                CultureInfo.CurrentCulture = de;
                CultureInfo.CurrentUICulture = de;
            }
        }
    }
}
