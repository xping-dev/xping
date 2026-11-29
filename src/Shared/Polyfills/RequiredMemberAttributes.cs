// SPDX-License-Identifier: MIT
// Copyright (c) Xping

#if !NET7_0_OR_GREATER

namespace System.Runtime.CompilerServices
{
    /// <summary>
    /// Polyfill that enables the C# 11 <c>required</c> modifier on netstandard2.0 targets.
    /// System.Text.Json recognizes it by name, so a required member is also required in JSON.
    /// </summary>
    [Microsoft.CodeAnalysis.Embedded]
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
    internal sealed class RequiredMemberAttribute : Attribute
    {
    }

    /// <summary>
    /// Polyfill the compiler emits beside <see cref="RequiredMemberAttribute"/> on netstandard2.0.
    /// </summary>
    [Microsoft.CodeAnalysis.Embedded]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = false)]
    internal sealed class CompilerFeatureRequiredAttribute(string featureName) : Attribute
    {
        /// <summary>Gets the name of the compiler feature.</summary>
        public string FeatureName { get; } = featureName;

        /// <summary>Gets a value indicating whether a compiler that doesn't know the feature may ignore it.</summary>
        public bool IsOptional { get; init; }
    }
}

namespace System.Diagnostics.CodeAnalysis
{
    /// <summary>
    /// Polyfill that marks a constructor as setting every required member, on netstandard2.0.
    /// </summary>
    [Microsoft.CodeAnalysis.Embedded]
    [AttributeUsage(AttributeTargets.Constructor, Inherited = false)]
    internal sealed class SetsRequiredMembersAttribute : Attribute
    {
    }
}

#endif
