// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Fingerprints;

namespace Xping.Cli.Tests.Fingerprints;

/// <summary>Spec 042 §7.1: a file's project is the nearest <c>.csproj</c> on disk.</summary>
public sealed class ProjectMapTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("xping-projects-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Touch(string path)
    {
        string full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, string.Empty);
    }

    [Fact]
    public void TheProjectIsTheNearestCsproj()
    {
        Touch("A.csproj");
        Touch("tests/Shop/Shop.Tests.csproj");
        Touch("tests/Shop/Cart/Deep/CartTests.cs");

        Project? project = new ProjectMap(_root).ProjectOf("tests/Shop/Cart/Deep/CartTests.cs");

        Assert.Equal(new Project("tests/Shop", "tests/Shop/Shop.Tests.csproj"), project);
    }

    [Fact]
    public void AProjectAtTheRootIsFound()
    {
        Touch("Root.Tests.csproj");

        Assert.Equal(new Project(string.Empty, "Root.Tests.csproj"), new ProjectMap(_root).ProjectOf("tests/CartTests.cs"));
    }

    [Fact]
    public void TwoProjectsInOneFolderAreNoProject()
    {
        Touch("Outer.csproj");
        Touch("tests/A.Tests.csproj");
        Touch("tests/B.Tests.csproj");

        Assert.Null(new ProjectMap(_root).ProjectOf("tests/CartTests.cs"));
    }

    [Fact]
    public void ASharedProjectIsNoProject()
    {
        Touch("tests/Shop.Tests.csproj");
        Touch("tests/Shared/Shared.projitems");
        Touch("tests/Common/Common.shproj");

        ProjectMap map = new(_root);

        Assert.Null(map.ProjectOf("tests/Shared/SharedTests.cs"));
        Assert.Null(map.ProjectOf("tests/Common/CommonTests.cs"));
    }

    [Fact]
    public void NoCsprojUpToTheRootIsNoProject() =>
        Assert.Null(new ProjectMap(_root).ProjectOf("tests/CartTests.cs"));

    [Fact]
    public void ANestedProjectsFilesAreItsOwn()
    {
        Touch("tests/Shop.Tests.csproj");
        Touch("tests/Inner/Inner.Tests.csproj");
        ProjectMap map = new(_root);

        Assert.Equal("tests/Inner", map.ProjectOf("tests/Inner/InnerTests.cs")!.Directory);
        Assert.Equal("tests/Inner", map.OwnerDirectory("tests/Inner/Support/Attribute.cs"));
        Assert.Equal("tests", map.OwnerDirectory("tests/Support/Attribute.cs"));
        Assert.True(new Project("tests", "tests/Shop.Tests.csproj").Contains("tests/Inner/InnerTests.cs"));
    }
}
