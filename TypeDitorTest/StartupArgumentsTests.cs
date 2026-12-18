using TypeDitor;
using TypeDitor.Commands;
using TypeD.Models.Data;

namespace TypeDitorTest;

public class StartupArgumentsTests
{
    [Fact]
    public void NoArgumentsOpensProjectWindow()
    {
        Assert.Null(Program.ParseProjectArgument(Array.Empty<string>()));
    }

    [Fact]
    public void ProjectArgumentResolvesRelativePath()
    {
        var path = Path.Combine("folder with spaces", "game.typeo");
        Assert.Equal(Path.GetFullPath(path), Program.ParseProjectArgument(new[] { "--other", "--project", path }));
    }

    [Fact]
    public void UnrelatedArgumentsDoNotChangeStartup()
    {
        Assert.Null(Program.ParseProjectArgument(new[] { "--other" }));
    }

    [Theory]
    [InlineData("--project")]
    [InlineData("--project", "")]
    [InlineData("--project", "game.txt")]
    [InlineData("--project", "--other")]
    [InlineData("--project", "game.typeo", "--project", "other.typeo")]
    public void InvalidArgumentsAreRejected(params string[] args)
    {
        Assert.Throws<ArgumentException>(() => Program.ParseProjectArgument(args));
    }

    [Fact]
    public void NewProjectResolvesDirectoryAndModules()
    {
        var parsed = Program.ParseNewProjectArguments(new[] { "--new-project", "MyGame",
            "--module", "Udrian@TypeOCore", "--module", "Udrian@TypeOTK-1.2.3" });
        Assert.Equal(Path.GetFullPath("MyGame"), parsed.Directory);
        Assert.Equal("TypeOCore", parsed.Modules[0].Name);
        Assert.Equal("1.2.3", parsed.Modules[1].Version);
    }

    [Theory]
    [InlineData("--new-project")]
    [InlineData("--module", "Udrian@TypeOCore")]
    [InlineData("--new-project", "Game", "--project", "Game.typeo")]
    [InlineData("--new-project", "Game", "--module", "TypeOCore")]
    [InlineData("--new-project", "Game", "--module", "Udrian@TypeOCore-")]
    [InlineData("--new-project", "Game", "--module", "Udrian@TypeOCore;dev")]
    [InlineData("--new-project", "Game", "--module", "Udrian@TypeOCore", "--module", "Udrian@TypeOCore-1.0")]
    public void RejectsInvalidNewProjectArguments(params string[] args) =>
        Assert.Throws<ArgumentException>(() => Program.ParseNewProjectArguments(args));

    [Fact]
    public void DefaultsToLatestCoreAndResolvesUnpinnedModules()
    {
        ModuleTypeO Version(string value)
        {
            var module = (ModuleTypeO)Activator.CreateInstance(typeof(ModuleTypeO), true);
            module.Version = value;
            return module;
        }
        var available = new[] { new ModuleList { Author = "Udrian", Name = "TypeOCore",
            Versions = new() { Version("1.2.0"), Version("1.10.0"), Version("2.0.0.dev") } } };
        var result = NewProjectCommand.ResolveModules(Array.Empty<ModuleDependency>(), available);
        Assert.Equal(("Udrian", "TypeOCore", "1.10.0", null), result.Single());
        var modules = Program.ParseNewProjectArguments(new[] { "--new-project", "Game", "--module", "Udrian@TypeOCore" }).Modules;
        Assert.Equal("1.10.0", NewProjectCommand.ResolveModules(modules, available).Single().Version);
        Assert.Throws<InvalidOperationException>(() => NewProjectCommand.ResolveModules(modules, Array.Empty<ModuleList>()));
    }

    [Fact]
    public void RefusesNonemptyProjectDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "TypeDitorTest-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "existing.txt");
        try
        {
            NewProjectCommand.ValidateDestination(directory);
            File.WriteAllText(file, "preserve");
            Assert.Throws<IOException>(() => NewProjectCommand.ValidateDestination(directory));
            Assert.Equal("preserve", File.ReadAllText(file));
        }
        finally
        {
            File.Delete(file);
            Directory.Delete(directory);
        }
    }
}
