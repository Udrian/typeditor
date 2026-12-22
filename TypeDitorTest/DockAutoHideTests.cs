using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Dock.Avalonia.Themes.Fluent;
using Dock.Model.Avalonia;
using Dock.Model.Avalonia.Json;
using Dock.Model.Controls;
using Dock.Model.Core;
using TypeD;
using TypeD.Models.Data;
using TypeD.Models.Data.SaveContexts;
using TypeD.Models.Data.SettingContexts;
using TypeD.Models.Interfaces;
using TypeDitor.View;
using TypeDitor.View.Dialogs.Project;
using TypeDitor.View.TypeDock;
using TypeDitor.View.Toolbars;

namespace TypeDitorTest;

[Collection("Avalonia UI")]
public class DockAutoHideTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ErrorDialogReturnsTheRecoveryDecision(bool openAnyway)
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(() =>
        {
            var owner = new Window();
            owner.Show();
            var dialog = new ErrorDetailsDialog("Error", "Failed", "Warning", "Details", allowOpenAnyway: true);
            var result = dialog.ShowDialog<bool>(owner);
            var button = dialog.FindControl<Button>("OpenAnywayButton");
            Assert.True(button.IsVisible);

            if (openAnyway)
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else
                dialog.Close();

            Assert.True(result.IsCompleted);
            Assert.Equal(openAnyway, result.Result);
            owner.Close();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task OrdinaryErrorDialogDoesNotOfferRecovery()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(() =>
        {
            var dialog = new ErrorDetailsDialog("Error", "Failed", "Hint", "Details");
            Assert.False(dialog.FindControl<Button>("OpenAnywayButton").IsVisible);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DefaultLayoutMatchesTheStandardPanelArrangement()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(() =>
        {
            var typed = typeof(TypeDInit).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(typed.GetType("TypeD.Models.HookModel", true));
            var panels = (IPanelModel)Activator.CreateInstance(typed.GetType("TypeD.Models.PanelModel", true));
            var resources = new TestResources(hooks, panels);
            panels.Init(resources);
            var factoryType = Assembly.Load("TypeDitor").GetType("TypeDitor.View.TypeDock.TypeDockFactory", true);
            var factory = (Factory)Activator.CreateInstance(factoryType, resources);
            foreach (var (id, position) in new[]
            {
                ("typed_componentexplorer", Alignment.Left),
                ("typed_componentbrowser", Alignment.Left),
                ("other_center", Alignment.Unset),
                ("typed_graph", Alignment.Unset),
                ("typed_viewer", Alignment.Unset),
                ("typed_content", Alignment.Bottom),
                ("typed_output", Alignment.Bottom),
                ("typed_properties", Alignment.Right),
                ("typed_commandhistory", Alignment.Right),
                ("typed_property_editor", Alignment.Right)
            })
            {
                panels.AttachPanel(id, id, new TextBlock(), position);
            }

            var layout = factory.CreateLayout();
            factoryType.GetMethod("InitializeLayout").Invoke(factory, new object[] { layout });

            Assert.Equal("typed_main_left", factory.FindDockable(layout, dockable => dockable.Id == "typed_componentexplorer").Owner.Id);
            Assert.Equal("typed_main_componentbrowser", factory.FindDockable(layout, dockable => dockable.Id == "typed_componentbrowser").Owner.Id);
            Assert.Equal("typed_main_center", factory.FindDockable(layout, dockable => dockable.Id == "typed_viewer").Owner.Id);
            var centerDock = Assert.IsAssignableFrom<IToolDock>(factory.FindDockable(layout, dockable => dockable.Id == "typed_viewer").Owner);
            Assert.Equal(new[] { "typed_viewer", "typed_graph", "other_center" }, centerDock.VisibleDockables.Select(dockable => dockable.Id));
            Assert.Equal("typed_viewer", centerDock.ActiveDockable.Id);
            Assert.Equal("typed_main_bottom", factory.FindDockable(layout, dockable => dockable.Id == "typed_content").Owner.Id);
            Assert.Equal("typed_main_bottom", factory.FindDockable(layout, dockable => dockable.Id == "typed_output").Owner.Id);
            Assert.Equal("typed_main_right", factory.FindDockable(layout, dockable => dockable.Id == "typed_properties").Owner.Id);
            Assert.Equal("typed_main_right", factory.FindDockable(layout, dockable => dockable.Id == "typed_commandhistory").Owner.Id);
            Assert.Equal("typed_main_property_editor", factory.FindDockable(layout, dockable => dockable.Id == "typed_property_editor").Owner.Id);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DefaultCenterOrderDoesNotOverrideSavedPanelLocations()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(() =>
        {
            var typed = typeof(TypeDInit).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(typed.GetType("TypeD.Models.HookModel", true));
            var panels = (IPanelModel)Activator.CreateInstance(typed.GetType("TypeD.Models.PanelModel", true));
            var resources = new TestResources(hooks, panels);
            panels.Init(resources);
            var factoryType = Assembly.Load("TypeDitor").GetType("TypeDitor.View.TypeDock.TypeDockFactory", true);
            var factory = (Factory)Activator.CreateInstance(factoryType, resources);
            panels.AttachPanel("other_center", "Other", new TextBlock(), Alignment.Unset);
            panels.AttachPanel("typed_graph", "Graph", new TextBlock(), Alignment.Unset);
            panels.AttachPanel("typed_viewer", "Viewer", new TextBlock(), Alignment.Unset);
            panels.AttachPanel("bottom", "Bottom", new TextBlock(), Alignment.Bottom);

            var layout = factory.CreateLayout();
            factoryType.GetMethod("InitializeLayout").Invoke(factory, new object[] { layout });
            var viewer = factory.FindDockable(layout, dockable => dockable.Id == "typed_viewer");
            var graph = factory.FindDockable(layout, dockable => dockable.Id == "typed_graph");
            var center = Assert.IsAssignableFrom<IToolDock>(viewer.Owner);
            Assert.Equal(new[] { "typed_viewer", "typed_graph", "other_center" }, center.VisibleDockables.Select(dockable => dockable.Id));

            var bottom = Assert.IsAssignableFrom<IToolDock>(factory.FindDockable(layout, dockable => dockable.Id == "bottom").Owner);
            factory.RemoveDockable(graph, collapse: false);
            factory.AddDockable(bottom, graph);
            var serializer = new AvaloniaDockSerializer();
            layout = serializer.Deserialize<IRootDock>(serializer.Serialize(layout));
            factoryType.GetMethod("InitializeLayout").Invoke(factory, new object[] { layout });

            Assert.Equal("typed_main_bottom", factory.FindDockable(layout, dockable => dockable.Id == "typed_graph").Owner.Id);
            Assert.Equal("typed_main_center", factory.FindDockable(layout, dockable => dockable.Id == "typed_viewer").Owner.Id);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LayoutPresetsRestorePanelsAndKeepTheSessionSeparate()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(() =>
        {
            var typed = typeof(TypeDInit).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(typed.GetType("TypeD.Models.HookModel", true));
            var panels = (IPanelModel)Activator.CreateInstance(typed.GetType("TypeD.Models.PanelModel", true));
            var resources = new TestResources(hooks, panels);
            panels.Init(resources);
            var factory = new TypeDockFactory(resources);
            panels.AttachPanel("typed_viewer", "Viewer", new TextBlock { Text = "Viewer content" }, Alignment.Unset);
            panels.AttachPanel("typed_graph", "Graph", new TextBlock { Text = "Graph content" }, Alignment.Unset);
            panels.AttachPanel("left", "Left", new TextBlock { Text = "Left content" }, Alignment.Left);
            var context = new MainWindowSettingContext();
            var settings = DispatchProxy.Create<ISettingModel, ComponentBrowserTests.CallbackProxy>();
            ((ComponentBrowserTests.CallbackProxy)(object)settings).Callback = (method, _) =>
                method.Name == nameof(ISettingModel.GetContext) ? context : null;

            var layout = factory.InitializeLayout(factory.CreateLayout());
            var dockControl = new DockControl { InitializeFactory = true, InitializeLayout = true, Factory = factory, Layout = layout };
            var window = new Window { Width = 900, Height = 600 };
            var presets = new DockLayoutPresets(factory, settings, layout);
            presets.LayoutChanged += () => dockControl.Layout = presets.Layout;
            var toolbar = new LayoutingToolbar(presets, window);
            var combo = toolbar.Children.OfType<ComboBox>().Single();
            var saveButton = toolbar.Children.OfType<Button>().Single(button => Equals(button.Content, "Save"));
            var deleteButton = toolbar.Children.OfType<Button>().Single(button => Equals(button.Content, "Delete"));
            DockPanel.SetDock(toolbar, Avalonia.Controls.Dock.Top);
            window.Content = new DockPanel { Children = { toolbar, dockControl } };
            window.Show();
            try
            {
                Update(window);
                Assert.Equal(new[] { "Original" }, presets.Names);
                Assert.False(presets.CanModify);
                Assert.False(saveButton.IsEnabled);
                Assert.False(deleteButton.IsEnabled);
                Assert.Throws<InvalidOperationException>(presets.Save);
                Assert.Throws<InvalidOperationException>(presets.Delete);
                Assert.Throws<ArgumentException>(() => presets.Create("original"));

                var left = factory.FindDockable(presets.Layout, dockable => dockable.Id == "left");
                factory.FloatDockable(left);
                Update(window);
                var oldHost = Assert.IsType<HostWindow>(Assert.Single(presets.Layout.Windows).Host);
                presets.Create("Floating");
                Assert.True(presets.CanModify);
                Assert.True(saveButton.IsEnabled);
                Assert.True(deleteButton.IsEnabled);
                Assert.Throws<ArgumentException>(() => presets.Create(" floating "));
                combo.SelectedItem = "Original";
                Update(window);
                Assert.Empty(presets.Layout.Windows ?? Array.Empty<IDockWindow>());
                Assert.False(oldHost.IsVisible);
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "Left content" && text.IsEffectivelyVisible);

                combo.SelectedItem = "Floating";
                Update(window);
                var host = Assert.IsType<HostWindow>(Assert.Single(presets.Layout.Windows).Host);
                host.UpdateLayout();
                Assert.True(host.IsVisible);
                Assert.Contains(host.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "Left content" && text.IsEffectivelyVisible);

                panels.ClosePanel("typed_viewer");
                presets.Create("Hidden");
                panels.OpenPanel("typed_viewer");
                presets.Reset();
                Update(window);
                Assert.False(panels.GetPanels().Single(panel => panel.ID == "typed_viewer").Open);
                panels.OpenPanel("typed_viewer");
                Update(window);
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "Viewer content" && text.IsEffectivelyVisible);
                presets.Save();
                panels.ClosePanel("typed_viewer");
                presets.Reset();
                Update(window);
                Assert.True(panels.GetPanels().Single(panel => panel.ID == "typed_viewer").Open);

                panels.ClosePanel("typed_viewer");
                var serializer = new AvaloniaDockSerializer();
                context.DockLayout.Value = serializer.Serialize(presets.Layout);
                context.DockPanelLocations.Value = factory.HiddenPanelLocations;
                var savedLayout = serializer.Deserialize<IRootDock>(context.DockLayout.Value);
                factory.ReleaseLayout(presets.Layout);
                factory.HiddenPanelLocations = context.DockPanelLocations.Value;
                savedLayout = factory.InitializeLayout(savedLayout);
                var restarted = new DockLayoutPresets(factory, settings, savedLayout);
                dockControl.Layout = savedLayout;
                restarted.LayoutChanged += () => dockControl.Layout = restarted.Layout;
                Update(window);
                Assert.Equal("Hidden", restarted.Selected);
                Assert.False(panels.GetPanels().Single(panel => panel.ID == "typed_viewer").Open);
                restarted.Reset();
                Update(window);
                Assert.True(panels.GetPanels().Single(panel => panel.ID == "typed_viewer").Open);
                restarted.Delete();
                Update(window);
                Assert.Equal("Original", restarted.Selected);
                Assert.DoesNotContain("Hidden", restarted.Names);
                Assert.Empty(restarted.Layout.Windows ?? Array.Empty<IDockWindow>());
                context.DockLayoutPresets.Value = """{"Broken":{"Layout":"null","HiddenPanelLocations":"{}"}}""";
                var invalid = new DockLayoutPresets(factory, settings, restarted.Layout);
                Assert.Throws<System.Text.Json.JsonException>(() => invalid.Select("Broken"));
                Assert.Same(restarted.Layout, invalid.Layout);
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "Viewer content" && text.IsEffectivelyVisible);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NamedLayoutsAndSessionAreWrittenToUserSettings()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(() =>
        {
            var assembly = typeof(TypeDInit).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.HookModel", true));
            var panels = (IPanelModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.PanelModel", true));
            var panelResources = new TestResources(hooks, panels);
            panels.Init(panelResources);
            var settings = (ISettingModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.SettingModel", true));
            var settingResources = new SettingResources(hooks, settings);
            settings.Init(settingResources);

            var projectName = "LayoutPresetsTest-" + Guid.NewGuid().ToString("N");
            var constructor = typeof(Project).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
            var dto = System.Text.Json.JsonSerializer.Deserialize(
                $$"""{"ProjectName":"{{projectName}}"}""", constructor.GetParameters()[1].ParameterType);
            var project = (Project)constructor.Invoke(new[] { Path.Combine(Path.GetTempPath(), projectName), dto });
            var userFolder = settings.GetPath(project, SettingLevel.User);
            try
            {
                settings.InitContext<MainWindowSettingContext>(project);
                var factory = new TypeDockFactory(panelResources);
                panels.AttachPanel("viewer", "Viewer", new TextBlock(), Alignment.Unset);
                panels.AttachPanel("graph", "Graph", new TextBlock(), Alignment.Unset);
                var layout = factory.InitializeLayout(factory.CreateLayout());
                var toolbarPanel = new TypeD.View.ToolbarPanel();
                toolbarPanel.Children.Add(new Border { Tag = "First" });
                toolbarPanel.Children.Add(new Border { Tag = "Second" });
                var toolbar = new ToolbarLayout(toolbarPanel, settings);
                toolbar.Initialize();
                toolbar.Apply(new ToolbarLayout.State
                {
                    Order = "Second;First",
                    Rows = new Dictionary<string, int> { ["First"] = 1 },
                    HiddenGroups = new[] { "Second" }
                });
                var presets = new DockLayoutPresets(factory, settings, layout, toolbar);
                presets.Create("My layout");
                toolbar.Apply(new ToolbarLayout.State());
                panels.ClosePanel("viewer");
                var context = settings.GetContext<MainWindowSettingContext>(SettingLevel.User);
                context.DockLayout.Value = new AvaloniaDockSerializer().Serialize(layout);
                context.DockPanelLocations.Value = factory.HiddenPanelLocations;
                settings.SetContext(context);

                var contexts = (Dictionary<SettingLevel, List<SettingContext>>)settings.GetType()
                    .GetProperty("Contexts", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(settings);
                var save = new SettingSaveContext();
                save.Init(settingResources);
                save.Settings.Add(contexts[SettingLevel.User].Single());
                save.SaveAction(project).GetAwaiter().GetResult();
                settings.InitContext<MainWindowSettingContext>(project);
                var reloaded = settings.GetContext<MainWindowSettingContext>(SettingLevel.User);
                Assert.Equal("My layout", reloaded.SelectedDockLayout.Value);
                Assert.Contains("My layout", reloaded.DockLayoutPresets.Value);
                Assert.Contains("viewer", reloaded.DockPanelLocations.Value);
                var sessionLayout = new AvaloniaDockSerializer().Deserialize<IRootDock>(reloaded.DockLayout.Value);
                Assert.Contains(sessionLayout.HiddenDockables, dockable => dockable.Id == "viewer");
                Assert.Equal(string.Empty, reloaded.ToolbarGroupOrder.Value);
                Assert.Equal("[]", reloaded.HiddenToolbarGroups.Value);
                var restartedToolbar = new ToolbarLayout(toolbarPanel, settings);
                restartedToolbar.Initialize();
                var restartedPresets = new DockLayoutPresets(factory, settings, layout, restartedToolbar);
                restartedPresets.Select("My layout");
                Assert.Equal(new[] { "Second", "First" }, toolbarPanel.Children.Select(child => (string)child.Tag));
                Assert.False(toolbarPanel.Children[0].IsVisible);
                Assert.Contains("\"First\":1", settings.GetContext<MainWindowSettingContext>(SettingLevel.User).ToolbarGroupRows.Value);
            }
            finally
            {
                if (Directory.Exists(userFolder))
                    Directory.Delete(userFolder, true);
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LayoutPresetsRestoreToolbarOrderRowsAndVisibility()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(() =>
        {
            var assembly = typeof(TypeDInit).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.HookModel", true));
            var panels = (IPanelModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.PanelModel", true));
            var resources = new TestResources(hooks, panels);
            panels.Init(resources);
            panels.AttachPanel("viewer", "Viewer", new TextBlock(), Alignment.Unset);
            var context = new MainWindowSettingContext();
            var settings = DispatchProxy.Create<ISettingModel, ComponentBrowserTests.CallbackProxy>();
            ((ComponentBrowserTests.CallbackProxy)(object)settings).Callback = (method, _) =>
                method.Name == nameof(ISettingModel.GetContext) ? context : null;
            var factory = new TypeDockFactory(resources);
            var layout = factory.InitializeLayout(factory.CreateLayout());
            var dockControl = new DockControl { InitializeFactory = true, InitializeLayout = true, Factory = factory, Layout = layout };
            var panel = new TypeD.View.ToolbarPanel();
            var toolbarLayout = new ToolbarLayout(panel, settings);
            var presets = new DockLayoutPresets(factory, settings, layout, toolbarLayout);
            presets.LayoutChanged += () => dockControl.Layout = presets.Layout;
            var window = new Window { Width = 900, Height = 600 };
            var layouting = new LayoutingToolbar(presets, window);
            var combo = layouting.Children.OfType<ComboBox>().Single();
            var first = new Border { Tag = "First", Width = 60, Height = 24 };
            var second = new Border { Tag = "Second", Width = 60, Height = 24 };
            var layoutGroup = new Border { Tag = "Layouting", Child = layouting };
            panel.Children.Add(first);
            panel.Children.Add(second);
            panel.Children.Add(layoutGroup);
            toolbarLayout.Initialize();
            DockPanel.SetDock(panel, Avalonia.Controls.Dock.Top);
            window.Content = new DockPanel { Children = { panel, dockControl } };
            window.Show();
            try
            {
                Update(window);
                panel.MoveGroup(first, new Point(0, panel.Bounds.Height + 10));
                toolbarLayout.ToggleVisibility(second);
                Update(window);
                presets.Create("Work");
                Assert.Equal(new[] { "Second", "Layouting", "First" }, panel.Children.Select(child => (string)child.Tag));
                Assert.True(first.Bounds.Y > layoutGroup.Bounds.Y);
                Assert.False(second.IsVisible);

                combo.SelectedItem = "Original";
                Update(window);
                Assert.Equal(new[] { "First", "Second", "Layouting" }, panel.Children.Select(child => (string)child.Tag));
                Assert.True(second.IsVisible);
                Assert.Equal("{}", context.ToolbarGroupRows.Value);

                combo.SelectedItem = "Work";
                Update(window);
                Assert.Equal(new[] { "Second", "Layouting", "First" }, panel.Children.Select(child => (string)child.Tag));
                Assert.False(second.IsVisible);
                Assert.True(first.Bounds.Y > layoutGroup.Bounds.Y);

                toolbarLayout.ToggleVisibility(second);
                panel.MoveGroup(first, new Point(0, -10));
                Update(window);
                var sessionOrder = context.ToolbarGroupOrder.Value;
                var sessionRows = context.ToolbarGroupRows.Value;
                var restartedPanel = new TypeD.View.ToolbarPanel();
                foreach (var name in new[] { "First", "Second", "Layouting" })
                    restartedPanel.Children.Add(new Border { Tag = name });
                var restartedToolbar = new ToolbarLayout(restartedPanel, settings);
                restartedToolbar.Initialize();
                Assert.Equal(sessionOrder.Split(';'), restartedPanel.Children.Select(child => (string)child.Tag));
                Assert.All(restartedPanel.Children, child => Assert.True(child.IsVisible));
                Assert.Equal(sessionRows, context.ToolbarGroupRows.Value);

                presets.Reset();
                Update(window);
                Assert.False(second.IsVisible);
                Assert.True(first.Bounds.Y > layoutGroup.Bounds.Y);
                toolbarLayout.ToggleVisibility(second);
                presets.Save();
                toolbarLayout.ToggleVisibility(second);
                presets.Reset();
                Assert.True(second.IsVisible);

                var json = System.Text.Json.Nodes.JsonNode.Parse(context.DockLayoutPresets.Value);
                json["Work"].AsObject().Remove("Toolbar");
                context.DockLayoutPresets.Value = json.ToJsonString();
                var legacy = new DockLayoutPresets(factory, settings, presets.Layout, toolbarLayout);
                legacy.LayoutChanged += () => dockControl.Layout = legacy.Layout;
                legacy.Select("Original");
                toolbarLayout.ToggleVisibility(second);
                legacy.Select("Work");
                Assert.False(second.IsVisible);

                json["Work"]["Toolbar"] = System.Text.Json.Nodes.JsonNode.Parse("""{"Order":"","Rows":null,"HiddenGroups":[]}""");
                context.DockLayoutPresets.Value = json.ToJsonString();
                var invalid = new DockLayoutPresets(factory, settings, legacy.Layout, toolbarLayout);
                var previousLayout = invalid.Layout;
                Assert.Throws<System.Text.Json.JsonException>(() => invalid.Select("Work"));
                Assert.Same(previousLayout, invalid.Layout);
                Assert.False(second.IsVisible);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CommandPaletteSavesAndLoadsChosenLayout()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(() =>
        {
            var assembly = typeof(TypeDInit).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.HookModel", true));
            var panels = (IPanelModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.PanelModel", true));
            var resources = new TestResources(hooks, panels);
            panels.Init(resources);
            var context = new MainWindowSettingContext();
            var settings = DispatchProxy.Create<ISettingModel, ComponentBrowserTests.CallbackProxy>();
            ((ComponentBrowserTests.CallbackProxy)(object)settings).Callback = (method, _) =>
                method.Name == nameof(ISettingModel.GetContext) ? context : null;
            var registry = (IEditorCommandRegistry)Activator.CreateInstance(assembly.GetType("TypeD.Models.EditorCommandRegistry", true));
            registry.Init(new SettingResources(hooks, settings));
            var factory = new TypeDockFactory(resources);
            panels.AttachPanel("viewer", "Viewer", new TextBlock { Text = "Viewer" }, Alignment.Unset);
            panels.AttachPanel("graph", "Graph", new TextBlock { Text = "Graph" }, Alignment.Unset);
            var layout = factory.InitializeLayout(factory.CreateLayout());
            var control = new DockControl { InitializeFactory = true, InitializeLayout = true, Factory = factory, Layout = layout };
            var owner = new Window { Width = 900, Height = 600, Content = control };
            var presets = new DockLayoutPresets(factory, settings, layout);
            presets.LayoutChanged += () => control.Layout = presets.Layout;
            var registrations = LayoutCommands.Register(registry, presets, owner).ToArray();
            owner.Show();
            try
            {
                Update(owner);
                var initialPalette = new CommandPaletteWindow(registry, hooks);
                Assert.DoesNotContain(initialPalette.FilteredCommands, command => command.Id == "layout.save");
                Assert.Contains(initialPalette.FilteredCommands, command => command.Id == "layout.load");
                Assert.False(registry.Execute("layout.save"));

                presets.Create("Work");
                panels.ClosePanel("viewer");
                var savePalette = new CommandPaletteWindow(registry, hooks);
                savePalette.Show(owner);
                savePalette.FindControl<TextBox>("SearchBox").Text = "save layout";
                Update(savePalette);
                var saveCommand = Assert.Single(savePalette.GetVisualDescendants().OfType<Button>(),
                    button => button.DataContext is EditorCommand command && command.Id == "layout.save");
                saveCommand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Update(owner);

                panels.OpenPanel("viewer");
                presets.Select("Original");
                Update(owner);
                var loadPalette = new CommandPaletteWindow(registry, hooks);
                loadPalette.Show(owner);
                loadPalette.FindControl<TextBox>("SearchBox").Text = "load layout";
                Update(loadPalette);
                var loadCommand = Assert.Single(loadPalette.GetVisualDescendants().OfType<Button>(),
                    button => button.DataContext is EditorCommand command && command.Id == "layout.load");
                loadCommand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Update(owner);
                var selector = Assert.Single(owner.OwnedWindows, window => window.Title == "Load layout" && window.IsVisible);
                var list = Assert.Single(selector.GetVisualDescendants().OfType<ListBox>());
                Assert.Equal(new[] { "Original", "Work" }, list.Items.Cast<string>());
                list.SelectedItem = "Work";
                list.Focus();
                selector.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
                Update(owner);
                Assert.False(selector.IsVisible);
                Assert.Equal("Work", presets.Selected);
                Assert.False(panels.GetPanels().Single(panel => panel.ID == "viewer").Open);

                panels.OpenPanel("viewer");
                Assert.True(registry.Execute("layout.load"));
                Update(owner);
                selector = Assert.Single(owner.OwnedWindows, window => window.Title == "Load layout" && window.IsVisible);
                Assert.Single(selector.GetVisualDescendants().OfType<Button>(), button => button.Name == "Load")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Update(owner);
                Assert.False(panels.GetPanels().Single(panel => panel.ID == "viewer").Open);

                Assert.True(registry.Execute("layout.load"));
                Update(owner);
                selector = Assert.Single(owner.OwnedWindows, window => window.Title == "Load layout" && window.IsVisible);
                Assert.Single(selector.GetVisualDescendants().OfType<ListBox>()).SelectedItem = "Original";
                Assert.Single(selector.GetVisualDescendants().OfType<Button>(), button => button.Name == "Cancel")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Update(owner);
                Assert.Equal("Work", presets.Selected);
                Assert.False(panels.GetPanels().Single(panel => panel.ID == "viewer").Open);

                Assert.True(registry.Execute("layout.load"));
                Update(owner);
                selector = Assert.Single(owner.OwnedWindows, window => window.Title == "Load layout" && window.IsVisible);
                Assert.Single(selector.GetVisualDescendants().OfType<ListBox>()).SelectedItem = "Original";
                Assert.Single(selector.GetVisualDescendants().OfType<Button>(), button => button.Name == "Load")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Update(owner);
                Assert.Equal("Original", presets.Selected);
                Assert.True(panels.GetPanels().Single(panel => panel.ID == "viewer").Open);
                Assert.False(registry.Execute("layout.save"));
            }
            finally
            {
                foreach (var registration in registrations)
                    registration.Dispose();
                owner.Close();
            }
            Assert.DoesNotContain(registry.Commands, command => command.Id is "layout.save" or "layout.load");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ClosingAndReopeningPanelRestoresItsTabbedLocationAndActivatesIt()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(() =>
        {
            var typed = typeof(TypeDInit).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(typed.GetType("TypeD.Models.HookModel", true));
            var panels = (IPanelModel)Activator.CreateInstance(typed.GetType("TypeD.Models.PanelModel", true));
            var resources = new TestResources(hooks, panels);
            panels.Init(resources);
            var factoryType = Assembly.Load("TypeDitor").GetType("TypeDitor.View.TypeDock.TypeDockFactory", true);
            var factory = (Factory)Activator.CreateInstance(factoryType, resources);
            panels.AttachPanel("typed_componentexplorer", "Component Explorer", new TextBlock(), Alignment.Left);
            panels.AttachPanel("typed_componentbrowser", "Component Browser", new TextBlock(), Alignment.Left);
            panels.AttachPanel("typed_viewer", "Viewer", new TextBlock(), Alignment.Unset);
            panels.AttachPanel("typed_content", "Content", new TextBlock(), Alignment.Bottom);
            panels.AttachPanel("typed_output", "Output", new TextBlock(), Alignment.Bottom);
            panels.AttachPanel("typed_properties", "Properties", new TextBlock(), Alignment.Right);
            panels.AttachPanel("typed_commandhistory", "Command History", new TextBlock(), Alignment.Right);
            panels.AttachPanel("typed_property_editor", "Property Editor", new TextBlock(), Alignment.Right);
            panels.AttachPanel("graph", "Graph", new TextBlock(), Alignment.Unset);

            var layout = factory.CreateLayout();
            factoryType.GetMethod("InitializeLayout").Invoke(factory, new object[] { layout });
            var viewer = factory.FindDockable(layout, dockable => dockable.Id == "typed_viewer");
            var graph = factory.FindDockable(layout, dockable => dockable.Id == "graph");
            var originalDock = Assert.IsAssignableFrom<IToolDock>(viewer.Owner);
            var originalDockId = originalDock.Id;
            var originalIndex = originalDock.VisibleDockables.IndexOf(viewer);

            factory.SetActiveDockable(graph);
            panels.ClosePanel("typed_viewer");
            Assert.Contains(viewer, layout.HiddenDockables);

            var savedLocations = (string)factoryType.GetProperty("HiddenPanelLocations").GetValue(factory);
            var serializer = new AvaloniaDockSerializer();
            layout = serializer.Deserialize<IRootDock>(serializer.Serialize(layout));

            var reopenedHooks = (IHookModel)Activator.CreateInstance(typed.GetType("TypeD.Models.HookModel", true));
            var reopenedPanels = (IPanelModel)Activator.CreateInstance(typed.GetType("TypeD.Models.PanelModel", true));
            var reopenedResources = new TestResources(reopenedHooks, reopenedPanels);
            reopenedPanels.Init(reopenedResources);
            var reopenedFactory = (Factory)Activator.CreateInstance(factoryType, new object[] { reopenedResources, savedLocations });
            reopenedPanels.AttachPanel("typed_componentexplorer", "Component Explorer", new TextBlock(), Alignment.Left);
            reopenedPanels.AttachPanel("typed_componentbrowser", "Component Browser", new TextBlock(), Alignment.Left);
            reopenedPanels.AttachPanel("typed_viewer", "Viewer", new TextBlock(), Alignment.Unset);
            reopenedPanels.AttachPanel("typed_content", "Content", new TextBlock(), Alignment.Bottom);
            reopenedPanels.AttachPanel("typed_output", "Output", new TextBlock(), Alignment.Bottom);
            reopenedPanels.AttachPanel("typed_properties", "Properties", new TextBlock(), Alignment.Right);
            reopenedPanels.AttachPanel("typed_commandhistory", "Command History", new TextBlock(), Alignment.Right);
            reopenedPanels.AttachPanel("typed_property_editor", "Property Editor", new TextBlock(), Alignment.Right);
            reopenedPanels.AttachPanel("graph", "Graph", new TextBlock(), Alignment.Unset);
            factoryType.GetMethod("InitializeLayout").Invoke(reopenedFactory, new object[] { layout });

            var hiddenViewer = Assert.Single(layout.HiddenDockables, dockable => dockable.Id == "typed_viewer");

            reopenedPanels.OpenPanel("typed_viewer");

            Assert.DoesNotContain(hiddenViewer, layout.HiddenDockables);
            var restoredDock = Assert.IsAssignableFrom<IToolDock>(hiddenViewer.Owner);
            Assert.Equal(originalDockId, restoredDock.Id);
            Assert.Equal(originalIndex, restoredDock.VisibleDockables.IndexOf(hiddenViewer));
            Assert.Same(hiddenViewer, restoredDock.ActiveDockable);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ReopenedPanelContentIsVisibleInItsDock()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(() =>
        {
            var typed = typeof(TypeDInit).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(typed.GetType("TypeD.Models.HookModel", true));
            var panels = (IPanelModel)Activator.CreateInstance(typed.GetType("TypeD.Models.PanelModel", true));
            var resources = new TestResources(hooks, panels);
            panels.Init(resources);
            var factoryType = Assembly.Load("TypeDitor").GetType("TypeDitor.View.TypeDock.TypeDockFactory", true);
            var factory = (Factory)Activator.CreateInstance(factoryType, resources);
            panels.AttachPanel("typed_componentexplorer", "Component Explorer", new TextBlock(), Alignment.Left);
            panels.AttachPanel("typed_componentbrowser", "Component Browser", new TextBlock(), Alignment.Left);
            panels.AttachPanel("typed_viewer", "Viewer", new TextBlock { Text = "Viewer content" }, Alignment.Unset);
            panels.AttachPanel("typed_content", "Content", new TextBlock(), Alignment.Bottom);
            panels.AttachPanel("typed_output", "Output", new TextBlock(), Alignment.Bottom);
            panels.AttachPanel("typed_properties", "Properties", new TextBlock(), Alignment.Right);
            panels.AttachPanel("typed_commandhistory", "Command History", new TextBlock(), Alignment.Right);
            panels.AttachPanel("typed_property_editor", "Property Editor", new TextBlock(), Alignment.Right);
            panels.AttachPanel("graph", "Graph", new TextBlock { Text = "Graph content" }, Alignment.Unset);

            var layout = factory.CreateLayout();
            factoryType.GetMethod("InitializeLayout").Invoke(factory, new object[] { layout });
            var graph = factory.FindDockable(layout, dockable => dockable.Id == "graph");
            factory.SetActiveDockable(graph);
            var dockControl = new DockControl { InitializeFactory = true, InitializeLayout = true, Factory = factory, Layout = layout };
            var window = new Window { Width = 900, Height = 600, Content = dockControl };
            window.Show();
            try
            {
                Update(window);
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "Graph content" && text.IsEffectivelyVisible);
                Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "Viewer content" && text.IsEffectivelyVisible);

                panels.ClosePanel("typed_viewer");
                Update(window);
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "Graph content" && text.IsEffectivelyVisible);
                Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "Viewer content" && text.IsEffectivelyVisible);

                var initialViewer = Assert.IsAssignableFrom<Dock.Model.Avalonia.Controls.Tool>(
                    layout.HiddenDockables.Single(dockable => dockable.Id == "typed_viewer"));
                panels.OpenPanel("typed_viewer");
                Update(window);
                Assert.True(initialViewer.IsOpen);
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "Viewer content" && text.IsEffectivelyVisible);

                panels.ClosePanel("typed_viewer");
                Update(window);
                Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "Viewer content" && text.IsEffectivelyVisible);

                panels.SetPanelStatusWithoutNotify("typed_viewer", true);
                panels.OpenPanel("typed_viewer");
                Update(window);
                Assert.True(initialViewer.IsOpen);
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "Viewer content" && text.IsEffectivelyVisible);
                panels.ClosePanel("typed_viewer");
                Update(window);

                var savedLocations = (string)factoryType.GetProperty("HiddenPanelLocations").GetValue(factory);
                var serializer = new AvaloniaDockSerializer();
                layout = serializer.Deserialize<IRootDock>(serializer.Serialize(layout));

                var reopenedHooks = (IHookModel)Activator.CreateInstance(typed.GetType("TypeD.Models.HookModel", true));
                var reopenedPanels = (IPanelModel)Activator.CreateInstance(typed.GetType("TypeD.Models.PanelModel", true));
                var reopenedResources = new TestResources(reopenedHooks, reopenedPanels);
                reopenedPanels.Init(reopenedResources);
                var reopenedFactory = (Factory)Activator.CreateInstance(factoryType, new object[] { reopenedResources, savedLocations });
                reopenedPanels.AttachPanel("typed_componentexplorer", "Component Explorer", new TextBlock(), Alignment.Left);
                reopenedPanels.AttachPanel("typed_componentbrowser", "Component Browser", new TextBlock(), Alignment.Left);
                reopenedPanels.AttachPanel("typed_viewer", "Viewer", new TextBlock { Text = "Viewer content" }, Alignment.Unset);
                reopenedPanels.AttachPanel("typed_content", "Content", new TextBlock(), Alignment.Bottom);
                reopenedPanels.AttachPanel("typed_output", "Output", new TextBlock(), Alignment.Bottom);
                reopenedPanels.AttachPanel("typed_properties", "Properties", new TextBlock(), Alignment.Right);
                reopenedPanels.AttachPanel("typed_commandhistory", "Command History", new TextBlock(), Alignment.Right);
                reopenedPanels.AttachPanel("typed_property_editor", "Property Editor", new TextBlock(), Alignment.Right);
                reopenedPanels.AttachPanel("graph", "Graph", new TextBlock { Text = "Graph content" }, Alignment.Unset);
                factoryType.GetMethod("InitializeLayout").Invoke(reopenedFactory, new object[] { layout });
                window.Content = new DockControl
                {
                    InitializeFactory = true,
                    InitializeLayout = true,
                    Factory = reopenedFactory,
                    Layout = layout
                };
                Update(window);

                var viewer = Assert.IsAssignableFrom<Dock.Model.Avalonia.Controls.Tool>(
                    layout.HiddenDockables.Single(dockable => dockable.Id == "typed_viewer"));
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "Graph content" && text.IsEffectivelyVisible);
                reopenedPanels.OpenPanel("typed_viewer");
                Update(window);
                Assert.True(viewer.IsOpen);
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "Viewer content" && text.IsEffectivelyVisible);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task EachDefaultPanelRemainsVisibleAfterToolbarToggle()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(() =>
        {
            var typed = typeof(TypeDInit).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(typed.GetType("TypeD.Models.HookModel", true));
            var panels = (IPanelModel)Activator.CreateInstance(typed.GetType("TypeD.Models.PanelModel", true));
            var resources = new TestResources(hooks, panels);
            panels.Init(resources);
            var factoryType = Assembly.Load("TypeDitor").GetType("TypeDitor.View.TypeDock.TypeDockFactory", true);
            var factory = (Factory)Activator.CreateInstance(factoryType, resources);
            var panelIds = new[]
            {
                "typed_componentexplorer",
                "typed_componentbrowser",
                "typed_viewer",
                "typed_content",
                "typed_output",
                "typed_properties",
                "typed_commandhistory",
                "typed_property_editor"
            };
            foreach (var id in panelIds)
            {
                var position = id switch
                {
                    "typed_componentexplorer" or "typed_componentbrowser" => Alignment.Left,
                    "typed_content" or "typed_output" => Alignment.Bottom,
                    "typed_properties" or "typed_commandhistory" or "typed_property_editor" => Alignment.Right,
                    _ => Alignment.Unset
                };
                panels.AttachPanel(id, id, new TextBlock { Text = id }, position);
            }
            panels.AttachPanel("graph", "Graph", new TextBlock { Text = "graph" }, Alignment.Unset);

            var layout = factory.CreateLayout();
            factoryType.GetMethod("InitializeLayout").Invoke(factory, new object[] { layout });
            var dockControl = new DockControl { InitializeFactory = true, InitializeLayout = true, Factory = factory, Layout = layout };
            var window = new Window { Width = 900, Height = 600, Content = dockControl };
            window.Show();
            try
            {
                Update(window);
                foreach (var id in panelIds)
                {
                    factory.SetActiveDockable(factory.FindDockable(layout, dockable => dockable.Id == "graph"));
                    panels.ClosePanel(id);
                    Update(window);
                    Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(),
                        text => text.Text == id && text.IsEffectivelyVisible);

                    panels.OpenPanel(id);
                    Update(window);
                    Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                        text => text.Text == id && text.IsEffectivelyVisible);
                }
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FloatedPanelIsShownAndRestored()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(() =>
        {
            var typed = typeof(TypeDInit).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(typed.GetType("TypeD.Models.HookModel", true));
            var panels = (IPanelModel)Activator.CreateInstance(typed.GetType("TypeD.Models.PanelModel", true));
            var resources = new TestResources(hooks, panels);
            panels.Init(resources);
            var factoryType = Assembly.Load("TypeDitor").GetType("TypeDitor.View.TypeDock.TypeDockFactory", true);
            var factory = (Factory)Activator.CreateInstance(factoryType, resources);
            panels.AttachPanel("panel", "Panel", new TextBlock { Text = "Panel content" }, Alignment.Left);
            panels.AttachPanel("center", "Center", new TextBlock(), Alignment.Unset);

            var layout = factory.CreateLayout();
            factoryType.GetMethod("InitializeLayout").Invoke(factory, new object[] { layout });
            var serializer = new AvaloniaDockSerializer();
            string savedOnWindowChange = null;
            factory.WindowOpened += (_, _) => savedOnWindowChange = serializer.Serialize(layout);
            factory.WindowRemoved += (_, _) => savedOnWindowChange = serializer.Serialize(layout);
            var dockControl = new DockControl { InitializeFactory = true, InitializeLayout = true, Factory = factory, Layout = layout };
            var window = new Window { Width = 900, Height = 600, Content = dockControl };
            window.Show();
            try
            {
                Update(window);
                var panel = factory.FindDockable(layout, dockable => dockable.Id == "panel");
                factory.FloatDockable(panel);
                Update(window);
                var floating = Assert.Single(layout.Windows);
                Assert.Single(serializer.Deserialize<IRootDock>(savedOnWindowChange).Windows);
                var host = Assert.IsType<HostWindow>(floating.Host);
                host.UpdateLayout();
                Assert.True(host.IsVisible);
                Assert.Contains(host.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "Panel content" && text.IsEffectivelyVisible);
                Assert.True(panels.GetPanels().Single(p => p.ID == "panel").Open);

                var saved = serializer.Serialize(layout);
                floating.Exit();
                layout = serializer.Deserialize<IRootDock>(saved);
                factoryType.GetMethod("InitializeLayout").Invoke(factory, new object[] { layout });
                dockControl.Layout = layout;
                Update(window);
                var restored = Assert.Single(layout.Windows);
                host = Assert.IsType<HostWindow>(restored.Host);
                host.UpdateLayout();
                Assert.True(host.IsVisible);
                Assert.Contains(host.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == "Panel content" && text.IsEffectivelyVisible);
                Assert.True(panels.GetPanels().Single(p => p.ID == "panel").Open);
                var activations = 0;
                factory.WindowActivated += (_, _) => activations++;
                panels.OpenPanel("panel");
                Assert.True(activations > 0);

                host.Close();
                Update(window);
                Assert.False(panels.GetPanels().Single(p => p.ID == "panel").Open);
                Assert.Empty(layout.Windows);
                Assert.Empty(serializer.Deserialize<IRootDock>(savedOnWindowChange).Windows);
                panels.OpenPanel("panel");
                Update(window);
                Assert.True(panels.GetPanels().Single(p => p.ID == "panel").Open);
                panel = factory.FindDockable(layout, dockable => dockable.Id == "panel");
                Assert.NotNull(panel);
                factory.FloatDockable(panel);
                Update(window);
                Assert.Single(layout.Windows);
                panels.ClosePanel("panel");
                Update(window);
                Assert.False(panels.GetPanels().Single(p => p.ID == "panel").Open);
                Assert.Empty(layout.Windows);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RestoredLayoutShowsEachNewAutoHiddenPanel(bool initiallyPinned)
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(() =>
        {
            var typed = typeof(TypeDInit).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(typed.GetType("TypeD.Models.HookModel", true));
            var panels = (IPanelModel)Activator.CreateInstance(typed.GetType("TypeD.Models.PanelModel", true));
            var resources = new TestResources(hooks, panels);
            panels.Init(resources);
            var factoryType = Assembly.Load("TypeDitor").GetType("TypeDitor.View.TypeDock.TypeDockFactory", true);
            var factory = (Factory)Activator.CreateInstance(factoryType, resources);
            foreach (var id in new[] { "first", "second", "third" })
                panels.AttachPanel(id, id, new TextBlock { Text = id }, Alignment.Left);
            panels.AttachPanel("right", "right", new TextBlock { Text = "right" }, Alignment.Right);
            panels.AttachPanel("bottom", "bottom", new TextBlock { Text = "bottom" }, Alignment.Bottom);
            panels.AttachPanel("center", "center", new TextBlock(), Alignment.Unset);

            var layout = factory.CreateLayout();
            factoryType.GetMethod("InitializeLayout").Invoke(factory, new object[] { layout });
            if (initiallyPinned)
                factory.PinDockable(factory.FindDockable(layout, dockable => dockable.Id == "first"));
            var serializer = new AvaloniaDockSerializer();
            layout = serializer.Deserialize<IRootDock>(serializer.Serialize(layout));
            factoryType.GetMethod("InitializeLayout").Invoke(factory, new object[] { layout });

            var window = new Window
            {
                Width = 900,
                Height = 600,
                Content = new DockControl { InitializeFactory = true, InitializeLayout = true, Factory = factory, Layout = layout }
            };
            window.Show();
            try
            {
                Update(window);
                var ids = initiallyPinned
                    ? new[] { "second", "third", "right", "bottom" }
                    : new[] { "first", "second", "third", "right", "bottom" };
                foreach (var id in ids)
                {
                    var tool = factory.FindDockable(layout, dockable => dockable.Id == id);
                    var pin = window.GetVisualDescendants().OfType<Button>().Single(button =>
                        button.Name == "PART_PinButton" && button.IsEffectivelyVisible &&
                        ReferenceEquals(button.CommandParameter, tool));
                    Click(window, pin);
                    Update(window);

                    var tab = Assert.Single(window.GetVisualDescendants().OfType<ToolPinItemControl>(),
                        item => ((IDockable)item.DataContext).Id == id && item.IsEffectivelyVisible);
                    Assert.True(panels.GetPanels().Single(panel => panel.ID == id).Open);
                    Click(window, tab);
                    Update(window);
                    Assert.Same(tool, layout.PinnedDock?.ActiveDockable);
                    factory.HidePreviewingDockables(layout);
                    Update(window);
                }

                Assert.Equal(5, window.GetVisualDescendants().OfType<ToolPinItemControl>()
                    .Count(item => item.IsEffectivelyVisible));
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task PanelToolbarsDefaultToTheirPanelsWithoutOverwritingSavedLocations()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(() =>
        {
            var assembly = typeof(TypeDInit).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.HookModel", true));
            var panels = (IPanelModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.PanelModel", true));
            var resources = new TestResources(hooks, panels);
            panels.Init(resources);
            panels.AttachPanel("typed_graph", "Graph", new TextBlock(), Alignment.Unset);
            panels.AttachPanel("typed_timeline", "Timeline", new TextBlock(), Alignment.Bottom);
            var context = new MainWindowSettingContext();
            var settings = DispatchProxy.Create<ISettingModel, ComponentBrowserTests.CallbackProxy>();
            ((ComponentBrowserTests.CallbackProxy)(object)settings).Callback = (method, _) =>
                method.Name == nameof(ISettingModel.GetContext) ? context : null;
            var main = new TypeD.View.ToolbarPanel();
            var graph = new Border { Tag = "Graph" };
            var animation = new Border { Tag = "Animation Control" };
            var timeline = new Border { Tag = "Animation Timeline" };
            main.Children.Add(graph);
            main.Children.Add(animation);
            main.Children.Add(timeline);
            var toolbar = new ToolbarLayout(main, settings);
            var factory = new TypeDockFactory(resources)
            {
                PanelContentFactory = toolbar.PanelContent,
                PanelContentRemoved = toolbar.RemovePanel
            };
            var layout = factory.InitializeLayout(factory.CreateLayout());
            var host = (Border)toolbar.PanelContent(panels.GetPanels().Single(panel => panel.ID == "typed_graph"));
            var bottom = ((DockPanel)host.Child).Children[1];
            var timelineHost = (Border)toolbar.PanelContent(panels.GetPanels().Single(panel => panel.ID == "typed_timeline"));
            var timelineTop = ((DockPanel)timelineHost.Child).Children[0];
            var timelineBottom = ((DockPanel)timelineHost.Child).Children[1];
            toolbar.Initialize();
            Assert.Same(bottom, graph.Parent);
            Assert.Same(timelineTop, animation.Parent);
            Assert.Same(timelineTop, timeline.Parent);

            var presets = new DockLayoutPresets(factory, settings, layout, toolbar);
            toolbar.MoveTo(timeline, null, false);
            Assert.Same(main, timeline.Parent);
            toolbar.MoveTo(animation, "typed_timeline", true);
            Assert.Same(timelineBottom, animation.Parent);
            toolbar.Apply(toolbar.Capture(), persist: false);
            Assert.Same(timelineBottom, animation.Parent);
            toolbar.MoveTo(animation, null, false);
            Assert.Same(main, animation.Parent);
            toolbar.MoveTo(graph, "typed_graph", false);
            Assert.Same(((DockPanel)host.Child).Children[0], graph.Parent);
            toolbar.Apply(toolbar.Capture(), persist: false);
            Assert.Same(((DockPanel)host.Child).Children[0], graph.Parent);
            toolbar.MoveTo(graph, null, false);
            Assert.Same(main, graph.Parent);
            Assert.Equal("{}", context.ToolbarGroupLocations.Value);
            presets.Create("Main toolbar");

            var restartedMain = new TypeD.View.ToolbarPanel();
            var restartedGraph = new Border { Tag = "Graph" };
            var restartedAnimation = new Border { Tag = "Animation Control" };
            var restartedTimeline = new Border { Tag = "Animation Timeline" };
            restartedMain.Children.Add(restartedGraph);
            restartedMain.Children.Add(restartedAnimation);
            restartedMain.Children.Add(restartedTimeline);
            var restarted = new ToolbarLayout(restartedMain, settings);
            restarted.Initialize();
            Assert.Same(restartedMain, restartedGraph.Parent);
            Assert.Same(restartedMain, restartedAnimation.Parent);
            Assert.Same(restartedMain, restartedTimeline.Parent);

            presets.Select("Original");
            Assert.Same(bottom, graph.Parent);
            Assert.Same(timelineTop, animation.Parent);
            Assert.Same(timelineTop, timeline.Parent);
            presets.Select("Main toolbar");
            Assert.Same(main, graph.Parent);
            Assert.Same(main, animation.Parent);
            Assert.Same(main, timeline.Parent);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ToolbarGroupsDockToIndividualPanelsAndRestoreWithPresets()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(() =>
        {
            var assembly = typeof(TypeDInit).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.HookModel", true));
            var panels = (IPanelModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.PanelModel", true));
            var resources = new TestResources(hooks, panels);
            panels.Init(resources);
            panels.AttachPanel("viewer", "Viewer", new TextBlock { Text = "Viewer" }, Alignment.Unset);
            panels.AttachPanel("graph", "Graph", new TextBlock { Text = "Graph" }, Alignment.Unset);
            var context = new MainWindowSettingContext();
            var settings = DispatchProxy.Create<ISettingModel, ComponentBrowserTests.CallbackProxy>();
            ((ComponentBrowserTests.CallbackProxy)(object)settings).Callback = (method, _) =>
                method.Name == nameof(ISettingModel.GetContext) ? context : null;
            var toolbarPanel = new TypeD.View.ToolbarPanel { MinHeight = 8 };
            var toolbar = new ToolbarLayout(toolbarPanel, settings);
            var factory = new TypeDockFactory(resources)
            {
                PanelContentFactory = toolbar.PanelContent,
                PanelContentRemoved = toolbar.RemovePanel
            };
            var layout = factory.InitializeLayout(factory.CreateLayout());
            var presets = new DockLayoutPresets(factory, settings, layout, toolbar);
            var dockControl = new DockControl { InitializeFactory = true, InitializeLayout = true, Factory = factory, Layout = layout };
            presets.LayoutChanged += () => dockControl.Layout = presets.Layout;

            var definition = new TypeD.View.Toolbar();
            definition.Add("First", new TypeD.View.ToolbarItem { CreateControl = () => new Border { Width = 60, Height = 24 } });
            definition.Add("Second", new TypeD.View.ToolbarItem { CreateControl = () => new Border { Width = 60, Height = 24 } });
            definition.Add("Third", new TypeD.View.ToolbarItem { CreateControl = () => new Border { Width = 60, Height = 24 } });
            TypeD.Helpers.ViewHelper.InitToolbar(toolbarPanel, definition, null);
            toolbar.Initialize();
            DockPanel.SetDock(toolbarPanel, Avalonia.Controls.Dock.Top);
            var window = new Window
            {
                Width = 900,
                Height = 600,
                Content = new DockPanel { Children = { toolbarPanel, dockControl } }
            };
            window.Show();
            try
            {
                Update(window);
                var viewer = panels.GetPanels().Single(panel => panel.ID == "viewer");
                var host = (Border)toolbar.PanelContent(viewer);
                var first = toolbarPanel.Children[0];
                var second = toolbarPanel.Children[1];
                var third = toolbarPanel.Children[2];
                DragToolbarGroup(window, first, host, 0.25);
                Update(window);
                Assert.NotSame(toolbarPanel, first.Parent);
                Assert.Contains("\"PanelId\":\"viewer\"", context.ToolbarGroupLocations.Value);
                Assert.Contains("\"Bottom\":false", context.ToolbarGroupLocations.Value);
                DragToolbarGroup(window, second, host, 0.75);
                Update(window);
                Assert.NotSame(first.Parent, second.Parent);
                Assert.Contains("\"Bottom\":true", context.ToolbarGroupLocations.Value);
                DragToolbarGroup(window, third, host, 0.25);
                Update(window);
                Assert.Same(first.Parent, third.Parent);
                Assert.True(((TypeD.View.ToolbarPanel)first.Parent).Children.IndexOf(first)
                    < ((TypeD.View.ToolbarPanel)third.Parent).Children.IndexOf(third));
                presets.Create("Panel tools");

                factory.SetActiveDockable(factory.FindDockable(layout, dockable => dockable.Id == "graph"));
                Update(window);
                Assert.DoesNotContain(first, window.GetVisualDescendants());
                factory.SetActiveDockable(factory.FindDockable(layout, dockable => dockable.Id == "viewer"));
                Update(window);
                Assert.Contains(first, window.GetVisualDescendants());

                presets.Select("Original");
                Update(window);
                Assert.Same(toolbarPanel, first.Parent);
                Assert.Same(toolbarPanel, second.Parent);
                Assert.Same(toolbarPanel, third.Parent);
                presets.Select("Panel tools");
                Update(window);
                Assert.NotSame(toolbarPanel, first.Parent);
                Assert.NotSame(first.Parent, second.Parent);
                Assert.Same(first.Parent, third.Parent);
                Assert.Contains("\"PanelId\":\"viewer\"", context.ToolbarGroupLocations.Value);

                toolbar.MoveTo(first, null, false);
                Assert.Same(toolbarPanel, first.Parent);
                Assert.DoesNotContain("\"First\"", context.ToolbarGroupLocations.Value);

                panels.DetachPanel("viewer");
                Update(window);
                Assert.Same(toolbarPanel, second.Parent);
                Assert.Same(toolbarPanel, third.Parent);
                Assert.Contains("\"PanelId\":\"viewer\"", context.ToolbarGroupLocations.Value);
                panels.AttachPanel("viewer", "Viewer", new TextBlock { Text = "New viewer" }, Alignment.Unset);
                Update(window);
                Assert.NotSame(toolbarPanel, second.Parent);
                Assert.NotSame(toolbarPanel, third.Parent);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ToolbarGroupCanBeDraggedBetweenWindows()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(() =>
        {
            var assembly = typeof(TypeDInit).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.HookModel", true));
            var panels = (IPanelModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.PanelModel", true));
            panels.Init(new TestResources(hooks, panels));
            panels.AttachPanel("main", "Main", new Border(), Alignment.Unset);
            panels.AttachPanel("viewer", "Viewer", new Border(), Alignment.Unset);
            var context = new MainWindowSettingContext();
            var settings = DispatchProxy.Create<ISettingModel, ComponentBrowserTests.CallbackProxy>();
            ((ComponentBrowserTests.CallbackProxy)(object)settings).Callback = (method, _) =>
                method.Name == nameof(ISettingModel.GetContext) ? context : null;
            var mainToolbar = new TypeD.View.ToolbarPanel { MinHeight = 8 };
            var toolbar = new ToolbarLayout(mainToolbar, settings);
            var mainHost = toolbar.PanelContent(panels.GetPanels().Single(panel => panel.ID == "main"));
            var host = toolbar.PanelContent(panels.GetPanels().Single(panel => panel.ID == "viewer"));
            var definition = new TypeD.View.Toolbar();
            definition.Add("Tools", new TypeD.View.ToolbarItem { CreateControl = () => new Border { Width = 60, Height = 24 } });
            TypeD.Helpers.ViewHelper.InitToolbar(mainToolbar, definition, null);
            toolbar.Initialize();
            var group = mainToolbar.Children[0];
            var main = new Window
            {
                Position = new PixelPoint(0, 0), Width = 400, Height = 300,
                Content = new DockPanel { Children = { mainToolbar, mainHost } }
            };
            DockPanel.SetDock(mainToolbar, Avalonia.Controls.Dock.Top);
            var floating = new Window { Position = new PixelPoint(100, 40), Width = 400, Height = 300, Content = host };
            main.Show();
            floating.Show();
            try
            {
                Update(main);
                Update(floating);
                var grip = (Control)((StackPanel)((Border)group).Child).Children[0];
                var start = grip.TranslatePoint(new Point(grip.Bounds.Width / 2, grip.Bounds.Height / 2), main).Value;
                var target = host.TranslatePoint(new Point(host.Bounds.Width / 2, host.Bounds.Height * 0.25), floating).Value;
                var destination = main.PointToClient(floating.PointToScreen(target));
                main.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
                main.MouseMove(destination, RawInputModifiers.LeftMouseButton);
                main.MouseUp(destination, MouseButton.Left, RawInputModifiers.None);
                Update(floating);
                Assert.NotSame(mainToolbar, group.Parent);
                Assert.Contains("\"PanelId\":\"viewer\"", context.ToolbarGroupLocations.Value);
                Assert.Contains("\"Bottom\":false", context.ToolbarGroupLocations.Value);
            }
            finally
            {
                floating.Close();
                main.Close();
            }
        }, CancellationToken.None);
    }

    private static void DragToolbarGroup(Window window, Control group, Control target, double verticalFraction)
    {
        var grip = (Control)((StackPanel)((Border)group).Child).Children[0];
        var start = grip.TranslatePoint(new Point(grip.Bounds.Width / 2, grip.Bounds.Height / 2), window).Value;
        var destination = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height * verticalFraction), window).Value;
        window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(destination, RawInputModifiers.LeftMouseButton);
        window.MouseUp(destination, MouseButton.Left, RawInputModifiers.None);
    }

    private static void Update(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static void Click(Window window, Control control)
    {
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window).Value;
        window.MouseMove(point, RawInputModifiers.None);
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
    }

    public static class TestAppBuilder
    {
        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<TestApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
    }

    public sealed class TestApp : Application
    {
        public override void Initialize()
        {
            Styles.Add(new FluentTheme());
            Styles.Add(new DockFluentTheme());
        }
    }

    private sealed class TestResources(IHookModel hooks, IPanelModel panels) : IResourceModel
    {
        public void Init(IResourceModel resources) { }
        public T Get<T>() where T : class => typeof(T) == typeof(IHookModel) ? (T)hooks : typeof(T) == typeof(IPanelModel) ? (T)panels : null;
        public T Get<T>(string key) where T : class => throw new NotImplementedException();
        public void Add(List<object> values) => throw new NotImplementedException();
        public void Add(object value) => throw new NotImplementedException();
        public void Add(string key, object value) => throw new NotImplementedException();
        public void Add(List<Tuple<string, object>> values) => throw new NotImplementedException();
        public void Remove(string key) => throw new NotImplementedException();
    }

    private sealed class SettingResources(IHookModel hooks, ISettingModel settings) : IResourceModel
    {
        public void Init(IResourceModel resources) { }
        public T Get<T>() where T : class => hooks as T ?? settings as T;
        public T Get<T>(string key) where T : class => throw new NotImplementedException();
        public void Add(List<object> values) => throw new NotImplementedException();
        public void Add(object value) => throw new NotImplementedException();
        public void Add(string key, object value) => throw new NotImplementedException();
        public void Add(List<Tuple<string, object>> values) => throw new NotImplementedException();
        public void Remove(string key) => throw new NotImplementedException();
    }
}
