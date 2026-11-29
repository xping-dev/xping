// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Session.Models.Executions;

/// <summary>
/// Where in the test lifecycle a failing execution actually failed.
/// </summary>
/// <remarks>
/// <para>
/// A test that disagreed with an assertion and a test knocked over by a broken <c>[SetUp]</c> are both
/// recorded as <see cref="TestOutcome.Failed"/>, and they are different defects with different fixes.
/// The second one is not really N failing tests at all: it is one broken lifecycle member, reported
/// once per test that tried to use it. Without this field the report can say those N tests fail the
/// same way, but not that the fixture is the thing to fix.
/// </para>
/// <para>
/// There is no "unknown" value: a site nobody could determine is left absent
/// (<see cref="Failure.Site"/> is <see langword="null"/>), never guessed as <see cref="TestBody"/>.
/// </para>
/// <para>
/// Use <see cref="FailureSiteExtensions.IsLifecycle"/> rather than comparing against individual values
/// when asking whether shared lifecycle code was at fault.
/// </para>
/// </remarks>
public enum FailureSite
{
    /// <summary>The test method body.</summary>
    TestBody,

    /// <summary>
    /// Per-test setup: NUnit <c>[SetUp]</c>, MSTest <c>[TestInitialize]</c>, an xUnit test class
    /// constructor or <c>IAsyncLifetime.InitializeAsync</c>.
    /// </summary>
    TestSetup,

    /// <summary>
    /// Per-test teardown: NUnit <c>[TearDown]</c>, MSTest <c>[TestCleanup]</c>, an xUnit test class
    /// <c>Dispose</c> or <c>DisposeAsync</c>.
    /// </summary>
    TestTeardown,

    /// <summary>
    /// One-time fixture setup: NUnit <c>[OneTimeSetUp]</c>, MSTest <c>[ClassInitialize]</c>, or
    /// construction of an xUnit <c>IClassFixture&lt;T&gt;</c> or <c>ICollectionFixture&lt;T&gt;</c>.
    /// </summary>
    FixtureSetup,

    /// <summary>
    /// One-time fixture teardown: NUnit <c>[OneTimeTearDown]</c>, MSTest <c>[ClassCleanup]</c>, or
    /// disposal of an xUnit fixture.
    /// </summary>
    FixtureTeardown,

    /// <summary>
    /// Assembly-wide setup: a NUnit <c>[SetUpFixture]</c>'s one-time setup, or MSTest
    /// <c>[AssemblyInitialize]</c>.
    /// </summary>
    AssemblySetup,

    /// <summary>
    /// Assembly-wide teardown: a NUnit <c>[SetUpFixture]</c>'s one-time teardown, or MSTest
    /// <c>[AssemblyCleanup]</c>.
    /// </summary>
    AssemblyTeardown,
}
