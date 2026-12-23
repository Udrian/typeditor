using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Reflection;
using TypeD.Models.Data;
using TypeDitor.Models;
using TypeDitor.Models.Interfaces;
using TypeDitor.View.Dialogs.Tools;

namespace TypeDitorTest;

[Collection("Avalonia UI")]
public class ReleaseNotesTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "TypeDitorReleaseNotes-" + Guid.NewGuid().ToString("N"));
    private readonly ResourceModel _resources = new();
    private readonly IReleaseNotesModel _notes;

    public ReleaseNotesTests()
    {
        Directory.CreateDirectory(_directory);
        _resources.Add(new ReleaseNotesModel(_directory));
        _notes = _resources.Get<IReleaseNotesModel>();
    }

    [Fact]
    public void ModelIsRegisteredAndResolvedByInterface()
    {
        Assert.NotNull(_notes);
        Assert.Same(_notes, _resources.Get<ReleaseNotesModel>());
    }

    [Fact]
    public void PendingIncludesSkippedReleasesAndIgnoresLocalModules()
    {
        var path = Path.Combine(_directory, "notes.json");
        File.WriteAllText(path, """
            {"releases":[
              {"version":"1.3.0","features":["New feature"]},
              {"version":"1.2.0","fixes":["A fix"]},
              {"version":"1.1.0","breakingChanges":["Breaking"]},
              {"version":"1.0.0","features":["Old feature"]}
            ]}
            """);
        var source = new ReleaseNotesSource("module:test", "Test", "1.3.0", path, false);
        var local = new ReleaseNotesSource("module:local", "Local", "1.3.0", path, true);

        var first = Assert.Single(_notes.Pending(new[] { source, local }, new Dictionary<string, string>()));
        Assert.Contains("New feature", first.Body);
        Assert.DoesNotContain("A fix", first.Body);
        var update = Assert.Single(_notes.Pending(new[] { source, local },
            new Dictionary<string, string> { [source.Id] = "1.0.0" }));
        Assert.True(update.Available);
        Assert.Contains("A fix", update.Body);
        Assert.Contains("Breaking", update.Body);
        Assert.DoesNotContain("Old feature", update.Body);
        Assert.Empty(_notes.Pending(new[] { source }, new Dictionary<string, string> { [source.Id] = source.Version }));
        var history = _notes.History(source);
        Assert.Contains("Old feature", history.Body);

        var incomplete = Assert.Single(_notes.Pending(new[] { source },
            new Dictionary<string, string> { [source.Id] = "0.9.0" }));
        Assert.False(incomplete.Available);
        Assert.Contains("incomplete", incomplete.Body);
        var downgrade = Assert.Single(_notes.Pending(new[] { source with { Version = "1.1.0" } },
            new Dictionary<string, string> { [source.Id] = "1.3.0" }));
        Assert.True(downgrade.Available);
        Assert.Contains("Breaking", downgrade.Body);
        Assert.DoesNotContain("New feature", downgrade.Body);
    }

    [Fact]
    public void AcknowledgementsAreProjectSpecificAndIncludeUnreadableNotes()
    {
        var goodPath = Path.Combine(_directory, "good.json");
        var badPath = Path.Combine(_directory, "bad.json");
        File.WriteAllText(goodPath, """{"releases":[{"version":"2.0.0","features":["Ready"]}]}""");
        File.WriteAllText(badPath, """{"releases":[{"version":"1.0.0"},{"version":"1.0.0"}]}""");
        var good = new ReleaseNotesSource("editor:test", "Editor", "2.0.0", goodPath, false);
        var bad = new ReleaseNotesSource("module:bad", "Bad", "1.0.0", badPath, false);
        var missing = new ReleaseNotesSource("module:missing", "Missing", "1.0.0", Path.Combine(_directory, "missing.json"), false);
        var firstProject = Path.Combine(_directory, "first", "Game.typeo");
        var secondProject = Path.Combine(_directory, "second", "Game.typeo");
        var pending = _notes.Pending(new[] { good, bad, missing }, _notes.ReadAcknowledged(firstProject));
        Assert.True(pending[0].Available);
        Assert.False(pending[1].Available);
        Assert.Equal(2, pending.Count);
        _notes.Acknowledge(firstProject, pending);

        var reopened = _notes.ReadAcknowledged(firstProject);
        Assert.Equal("2.0.0", reopened[good.Id]);
        Assert.Equal("1.0.0", reopened[bad.Id]);
        Assert.False(reopened.ContainsKey(missing.Id));
        Assert.Empty(_notes.ReadAcknowledged(secondProject));
        Assert.Empty(_notes.Pending(new[] { good, bad, missing }, reopened));
        Assert.Single(_notes.Pending(new[] { bad with { Version = "1.1.0" } }, reopened));
    }

    [Fact]
    public void MissingNotesOrVersionDoNotTriggerPopupButRemainInHistory()
    {
        var path = Path.Combine(_directory, "notes.json");
        File.WriteAllText(path, """{"releases":[{"version":"1.0.0","features":["Old notes"]}]}""");
        var missingVersion = new ReleaseNotesSource("module:version", "Version", "2.0.0", path, false);
        var missingFile = new ReleaseNotesSource("module:missing", "Missing", "1.0.0",
            Path.Combine(_directory, "missing.json"), false);
        var emptyPath = Path.Combine(_directory, "empty.json");
        File.WriteAllText(emptyPath, """{"releases":[]}""");
        var empty = new ReleaseNotesSource("module:empty", "Empty", "1.0.0", emptyPath, false);
        var sources = new[] { missingVersion, missingFile, empty };

        Assert.Empty(_notes.Pending(sources, new Dictionary<string, string>()));
        Assert.Contains("Old notes", _notes.History(missingVersion).Body);
        Assert.False(_notes.History(missingFile).Available);
        Assert.False(_notes.History(empty).Available);

        File.WriteAllText(path, """{"releases":[{"version":"2.0.0","features":["New notes"]}]}""");
        Assert.Contains("New notes", Assert.Single(_notes.Pending(sources, new Dictionary<string, string>())).Body);
    }

    [Fact]
    public void CorruptAcknowledgementsAreReported()
    {
        var directory = Path.Combine(_directory, "store");
        var resources = new ResourceModel();
        resources.Add(new ReleaseNotesModel(directory));
        var notes = resources.Get<IReleaseNotesModel>();
        var projectPath = Path.Combine(_directory, "Game.typeo");
        notes.Acknowledge(projectPath, Array.Empty<ReleaseNotesSection>());
        File.WriteAllText(Assert.Single(Directory.GetFiles(directory)), "{");
        Assert.Throws<System.Text.Json.JsonException>(() => notes.ReadAcknowledged(projectPath));
    }

    [Fact]
    public void LocalModuleHistoryUsesItsSourceDirectoryWithoutTriggeringPopup()
    {
        File.WriteAllText(Path.Combine(_directory, "release-notes.json"),
            """{"releases":[{"version":"1.0.0","features":["Local history"]}]}""");
        var module = new TypeD.Models.Data.Module { Author = "Author", Name = "Example", Version = _directory + ";local" };
        var source = _notes.ModuleSource(module);
        Assert.True(source.IsLocal);
        Assert.Contains("Local history", _notes.History(source).Body);
        Assert.Empty(_notes.Pending(new[] { source }, new Dictionary<string, string>()));
    }

    [Fact]
    public async Task ClosingDoesNotAcknowledgeButHidePersistsAvailableNotes()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(DockAutoHideTests.TestAppBuilder));
        await session.Dispatch(() =>
        {
            var path = Path.Combine(_directory, "notes.json");
            File.WriteAllText(path, """{"releases":[{"version":"1.0.0","features":["Hello"]}]}""");
            var source = new ReleaseNotesSource("editor:test", "Editor", "1.0.0", path, false);
            var projectPath = Path.Combine(_directory, "Game.typeo");
            var sections = _notes.Pending(new[] { source }, _notes.ReadAcknowledged(projectPath));
            var close = new ReleaseNotesDialog(sections, _resources, projectPath);
            close.Show();
            Dispatcher.UIThread.RunJobs();
            close.UpdateLayout();
            Assert.Contains(close.GetVisualDescendants().OfType<TextBlock>(), text => text.Text != null && text.Text.Contains("Hello"));
            close.Close();
            Assert.Empty(_notes.ReadAcknowledged(projectPath));

            var hide = new ReleaseNotesDialog(sections, _resources, projectPath);
            hide.Show();
            hide.FindControl<Button>("HideButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("1.0.0", _notes.ReadAcknowledged(projectPath)[source.Id]);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task HidePersistsIncompleteNotesUntilNextVersion()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(DockAutoHideTests.TestAppBuilder));
        await session.Dispatch(() =>
        {
            var path = Path.Combine(_directory, "notes.json");
            File.WriteAllText(path, """{"releases":[{"version":"2.0.0","features":["Latest"]}]}""");
            var source = new ReleaseNotesSource("module:test", "Test", "2.0.0", path, false);
            var projectPath = Path.Combine(_directory, "Game.typeo");
            var previous = new ReleaseNotesSection { Source = source with { Version = "1.0.0" }, Available = true };
            _notes.Acknowledge(projectPath, new[] { previous });
            var sections = _notes.Pending(new[] { source }, _notes.ReadAcknowledged(projectPath));
            Assert.False(Assert.Single(sections).Available);

            var dialog = new ReleaseNotesDialog(sections, _resources, projectPath);
            dialog.Show();
            var hide = dialog.FindControl<Button>("HideButton");
            Assert.True(hide.IsEnabled);
            hide.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Empty(_notes.Pending(new[] { source }, _notes.ReadAcknowledged(projectPath)));
            Assert.Equal("2.0.0", _notes.ReadAcknowledged(projectPath)[source.Id]);
            File.WriteAllText(path, """{"releases":[{"version":"3.0.0","features":["Next"]},{"version":"2.0.0"}]}""");
            var next = Assert.Single(_notes.Pending(new[] { source with { Version = "3.0.0" } },
                _notes.ReadAcknowledged(projectPath)));
            Assert.Contains("Next", next.Body);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task AboutProvidesReleaseNotesForTheEditorAndModules()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(DockAutoHideTests.TestAppBuilder));
        await session.Dispatch(() =>
        {
            var constructor = typeof(Project).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
            var dto = System.Text.Json.JsonSerializer.Deserialize("""{"ProjectName":"Game"}""",
                constructor.GetParameters()[1].ParameterType);
            var project = (Project)constructor.Invoke(new[] { _directory, dto });
            project.Modules.Add(new TypeD.Models.Data.Module { Author = "Author", Name = "Example", Version = "1.0.0" });
            var dialog = new AboutDialog(project, _resources);
            dialog.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                dialog.UpdateLayout();
                var buttons = dialog.GetVisualDescendants().OfType<Button>()
                    .Where(button => Equals(button.Content, "Release notes")).ToArray();
                Assert.Equal(3, buttons.Length);
                var source = Assert.IsType<ReleaseNotesSource>(buttons.Single(button => button.Tag != null).Tag);
                Assert.Equal("Example", source.Name);
                Assert.Equal("1.0.0", source.Version);
            }
            finally
            {
                dialog.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public void InstalledEditorNotesAreBundled()
    {
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "release-notes.json")));
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "TypeD.release-notes.json")));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, true);
    }
}
