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
using TypeD.Models.Interfaces;
using TypeDitor.View.Dialogs.Project;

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
            Assert.Equal("typed_main_bottom", factory.FindDockable(layout, dockable => dockable.Id == "typed_content").Owner.Id);
            Assert.Equal("typed_main_bottom", factory.FindDockable(layout, dockable => dockable.Id == "typed_output").Owner.Id);
            Assert.Equal("typed_main_right", factory.FindDockable(layout, dockable => dockable.Id == "typed_properties").Owner.Id);
            Assert.Equal("typed_main_right", factory.FindDockable(layout, dockable => dockable.Id == "typed_commandhistory").Owner.Id);
            Assert.Equal("typed_main_property_editor", factory.FindDockable(layout, dockable => dockable.Id == "typed_property_editor").Owner.Id);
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
}
