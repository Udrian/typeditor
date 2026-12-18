using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.OpenGL.Controls;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using TypeDitor;
using TypeDitor.Automation;
using TypeD.View.Viewer;
using SkiaSharp;
using TypeD;
using TypeD.Models.Interfaces;
using TypeD.ViewModel;
using TypeDitor.Commands;
using TypeDitor.Models;

namespace TypeDitorTest;

[Collection("Avalonia UI")]
public class AutomationTests
{
    private const string Token = "0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData("--automation-port", "1234")]
    [InlineData("--project", "x.typeo", "--automation-port", "1234")]
    public void ParsesPort(params string[] args) => Assert.Equal(1234, Program.ParseAutomationPort(args));

    [Theory]
    [InlineData("--automation-port")]
    [InlineData("--automation-port", "0")]
    [InlineData("--automation-port", "65536")]
    [InlineData("--automation-port", "1", "--automation-port", "2")]
    public void RejectsInvalidPort(params string[] args) =>
        Assert.Throws<ArgumentException>(() => Program.ParseAutomationPort(args));

    [Fact]
    public async Task ServerAuthenticatesAndDispatchesOneRequest()
    {
        var calls = 0;
        using var server = new AutomationServer(0, Token, (request, _) =>
        {
            calls++;
            return Task.FromResult<object>(new { command = request.GetProperty("command").GetString() });
        }, _ => { });
        server.Start();

        using var denied = await Send(server.Port, """{"token":"wrong","command":"screenshot"}""");
        Assert.False(denied.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(0, calls);
        using var result = await Send(server.Port, JsonSerializer.Serialize(new { token = Token, command = "screenshot" }));
        Assert.True(result.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("screenshot", result.RootElement.GetProperty("result").GetProperty("command").GetString());
        Assert.Equal(1, calls);
        using var invalid = await Send(server.Port, "not json");
        Assert.False(invalid.RootElement.GetProperty("ok").GetBoolean());
        using var tooLarge = await Send(server.Port, new string('x', 65537));
        Assert.False(tooLarge.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(1, calls);
    }

    [Fact]
    public void ServerRequiresASecret()
    {
        Assert.Throws<ArgumentException>(() => new AutomationServer(0, "short", (_, _) =>
            Task.FromResult<object>(null), _ => { }));
    }

    [Fact]
    public async Task BackgroundWindowSelectionPrefersDialogAndIgnoresDisabledOrHiddenWindows()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(DockAutoHideTests.TestAppBuilder));
        await session.Dispatch(() =>
        {
            var main = new Window { ShowActivated = false };
            var dialog = new Window { ShowActivated = false };
            var hidden = new Window();
            main.Show();
            try
            {
                Assert.False(main.IsActive);
                Assert.Same(main, AutomationActions.SelectWindow(new[] { main, hidden }));
                _ = dialog.ShowDialog(main);
                Assert.Same(dialog, AutomationActions.SelectWindow(new[] { dialog, main, hidden }));
                main.IsEnabled = false;
                Assert.Same(dialog, AutomationActions.SelectWindow(new[] { main, dialog, hidden }));
                dialog.Close();
                Assert.Throws<InvalidOperationException>(() => AutomationActions.SelectWindow(new[] { main, hidden }));
            }
            finally
            {
                dialog.Close();
                main.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public void JsonCommandsShareExecutionConditionsAndRegistrationLifetime()
    {
        var resources = CommandResources();
        var registry = resources.Get<IEditorCommandRegistry>();
        var allowed = true;
        var value = 0;
        using var registration = registry.RegisterJson("test.set", "Set", "", "global", null,
            parameter => value = (int)parameter,
            payload => payload.GetProperty("value").GetInt32(),
            parameter => allowed && (int)parameter > 0);
        Assert.True(registry.Commands.Single().SupportsJson);
        using var payload = JsonDocument.Parse("""{"value":7}""");
        registry.ExecuteJson("test.set", payload.RootElement);
        Assert.Equal(7, value);
        Assert.True(registry.Execute("test.set", 8));
        Assert.Equal(8, value);
        allowed = false;
        Assert.Throws<InvalidOperationException>(() => registry.ExecuteJson("test.set", payload.RootElement));
        Assert.Equal(8, value);

        using var replacement = registry.Register("test.set", "Replacement", "", "global", null, _ => value++);
        registration.Dispose();
        Assert.False(registry.Commands.Single().SupportsJson);
        Assert.Throws<ArgumentException>(() => registry.ExecuteJson("test.set", payload.RootElement));
        Assert.Equal(8, value);
        replacement.Dispose();
        Assert.Throws<ArgumentException>(() => registry.ExecuteJson("test.set", payload.RootElement));
        Assert.Throws<ArgumentException>(() => registry.RegisterJson("test.async", "Async", "", "global", null,
            async _ => await Task.Yield(), EditorCommandPayloads.Empty));
    }

    [Fact]
    public void JsonUndoAndRedoUseExistingHistoryAndValidateEmptyPayloads()
    {
        var resources = CommandResources();
        var registry = resources.Get<IEditorCommandRegistry>();
        var history = resources.Get<ICommandHistoryModel>();
        var registrations = EditorCommandPayloads.RegisterHistory(registry, history).ToArray();
        using var empty = JsonDocument.Parse("{}");
        using var unexpected = JsonDocument.Parse("""{"extra":true}""");
        try
        {
            Assert.Throws<InvalidOperationException>(() => registry.ExecuteJson("edit.undo", empty.RootElement));
            var value = 1;
            history.Record("Change", "Test", () => value = 0, () => value = 1);
            Assert.Throws<ArgumentException>(() => registry.ExecuteJson("edit.undo", unexpected.RootElement));
            Assert.Equal(1, value);
            registry.ExecuteJson("edit.undo", empty.RootElement);
            Assert.Equal(0, value);
            registry.ExecuteJson("edit.redo", empty.RootElement);
            Assert.Equal(1, value);
            Assert.True(registry.TryExecuteShortcut("Ctrl+Z", "global"));
            Assert.Equal(0, value);
        }
        finally
        {
            foreach (var registration in registrations) registration.Dispose();
        }
        Assert.DoesNotContain(registry.Commands, command => command.Id.StartsWith("edit.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TcpExecutesJsonCameraCommandAndReportsFailuresWithoutChangingState()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(DockAutoHideTests.TestAppBuilder));
        var completed = await session.Dispatch<bool>(async () =>
        {
            var resources = CommandResources();
            var registry = resources.Get<IEditorCommandRegistry>();
            var cameras = resources.Get<IViewerCameraModel>();
            var camera = new ViewerCamera();
            cameras.Attach(camera);
            using var registration = EditorCommandPayloads.RegisterCamera(registry, cameras);
            var legacyCalls = 0;
            using var legacy = registry.Register("legacy", "Legacy", "", "global", null, _ => legacyCalls++);
            var previous = ViewModelBase.ResourceModel;
            var resourceProperty = typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel));
            resourceProperty.SetValue(null, resources);
            var window = new Window { Width = 200, Height = 100 };
            window.Show();
            using var server = new AutomationServer(0, Token, async (request, cancellation) =>
                await Dispatcher.UIThread.InvokeAsync(async () =>
                    await AutomationActions.ExecuteAsync(window, request, cancellation)), _ => { });
            server.Start();
            try
            {
                using var result = await Send(server.Port, JsonSerializer.Serialize(new
                {
                    token = Token, command = "command.execute", id = "viewer.set-camera",
                    payload = new { x = 25.5, y = -40, zoom = 2 }
                }));
                Assert.True(result.RootElement.GetProperty("ok").GetBoolean());
                Assert.True(result.RootElement.GetProperty("result").GetProperty("executed").GetBoolean());
                Assert.Equal((25.5, -40.0, 2.0), (camera.X, camera.Y, camera.Zoom));

                var invalidRequests = new[]
                {
                    """{"id":"viewer.set-camera"}""",
                    """{"id":"viewer.set-camera","payload":null}""",
                    """{"id":"viewer.set-camera","payload":[]}""",
                    """{"id":"viewer.set-camera","payload":{"x":1,"y":2}}""",
                    """{"id":"viewer.set-camera","payload":{"x":"1","y":2,"zoom":1}}""",
                    """{"id":"viewer.set-camera","payload":{"x":1e309,"y":2,"zoom":1}}""",
                    """{"id":"viewer.set-camera","payload":{"x":1,"y":2,"zoom":0}}""",
                    """{"id":"viewer.set-camera","payload":{"x":1,"y":2,"zoom":33}}""",
                    """{"id":"viewer.set-camera","payload":{"x":1,"y":2,"zoom":1,"extra":3}}""",
                    """{"id":"viewer.set-camera","payload":{"x":1,"x":2,"y":2,"zoom":1}}""",
                    """{"id":"missing","payload":{}}""",
                    """{"id":"legacy","payload":{}}"""
                };
                foreach (var invalid in invalidRequests)
                {
                    var request = $$"""{"token":"{{Token}}","command":"command.execute",{{invalid[1..]}}""";
                    using var response = await Send(server.Port, request);
                    Assert.False(response.RootElement.GetProperty("ok").GetBoolean());
                    Assert.False(string.IsNullOrWhiteSpace(response.RootElement.GetProperty("error").GetString()));
                    Assert.Equal((25.5, -40.0, 2.0), (camera.X, camera.Y, camera.Zoom));
                }
                Assert.Equal(0, legacyCalls);
                cameras.Detach(camera);
                using var disabled = await Send(server.Port, JsonSerializer.Serialize(new
                {
                    token = Token, command = "command.execute", id = "viewer.set-camera",
                    payload = new { x = 0, y = 0, zoom = 1 }
                }));
                Assert.False(disabled.RootElement.GetProperty("ok").GetBoolean());
                Assert.Contains("cannot currently execute", disabled.RootElement.GetProperty("error").GetString());
                Assert.Equal((25.5, -40.0, 2.0), (camera.X, camera.Y, camera.Zoom));
            }
            finally
            {
                window.Close();
                resourceProperty.SetValue(null, previous);
            }
            return true;
        }, CancellationToken.None);
        Assert.True(completed);
    }

    private static ResourceModel CommandResources()
    {
        object Model(string name) => Activator.CreateInstance(typeof(TypeDInit).Assembly.GetType("TypeD.Models." + name, true));
        var resources = new ResourceModel();
        resources.Add(new List<object> { Model("HookModel"), Model("SettingModel"), Model("EditorCommandRegistry"),
            Model("ViewerCameraModel"), Model("CommandHistoryModel") });
        return resources;
    }

    [Fact]
    public async Task MouseAndKeyboardReachControls()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(DockAutoHideTests.TestAppBuilder));
        Assert.True(await session.Dispatch<bool>(async () =>
        {
            var button = new Button { Content = "Click", Width = 100, Height = 40 };
            var text = new TextBox { Width = 200, Height = 40 };
            var window = new Window { Width = 300, Height = 200, Content = new StackPanel { Children = { button, text } } };
            var clicks = 0;
            var releaseRendered = false;
            button.Click += (_, _) => clicks++;
            button.AddHandler(InputElement.PointerReleasedEvent,
                (_, _) => window.RequestAnimationFrame(_ => releaseRendered = true),
                RoutingStrategies.Bubble, handledEventsToo: true);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            try
            {
                var point = button.TranslatePoint(new Point(20, 20), window).Value;
                await Run(window, new { command = "mouse.click", x = point.X, y = point.Y });
                Assert.Equal(1, clicks);
                Assert.True(releaseRendered);
                point = text.TranslatePoint(new Point(20, 20), window).Value;
                await Run(window, new { command = "mouse.click", x = point.X, y = point.Y });
                Assert.True(text.IsFocused);
                await Run(window, new { command = "text.input", text = "hello" });
                Assert.Equal("hello", text.Text);
                await Run(window, new { command = "key.press", key = "Back" });
                Assert.Equal("hell", text.Text);
                await Assert.ThrowsAsync<ArgumentException>(() => Run(window, new { command = "mouse.click", x = -1, y = 0 }));
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None));
    }

    [Fact]
    public async Task ScreenshotReturnsPngAtWindowPixelSize()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(ScreenshotAppBuilder));
        await session.Dispatch(async () =>
        {
            var window = new Window
            {
                Width = 240, Height = 100,
                Content = new Border { Background = Brushes.CornflowerBlue }
            };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            try
            {
                using var request = JsonDocument.Parse("""{"command":"screenshot"}""");
                var result = JsonSerializer.SerializeToElement(await AutomationActions.ExecuteAsync(window, request.RootElement, CancellationToken.None));
                Assert.Equal("png", result.GetProperty("format").GetString());
                Assert.Equal(240, result.GetProperty("width").GetInt32());
                Assert.Equal(100, result.GetProperty("height").GetInt32());
                Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 },
                    Convert.FromBase64String(result.GetProperty("image").GetString()).Take(8).ToArray());
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task TcpScreenshotCompositesViewerPixelsBelowOtherControls()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(ScreenshotAppBuilder));
        await session.Dispatch(async () =>
        {
            var viewer = new ScreenshotViewer();
            var overlay = new Border { Width = 20, Height = 20, Background = Brushes.Lime,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, ZIndex = 1 };
            var window = new Window { Width = 100, Height = 100,
                Content = new Grid { Children = { viewer, overlay } } };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            using var server = new AutomationServer(0, Token, async (request, cancellation) =>
                await Dispatcher.UIThread.InvokeAsync(async () =>
                    await AutomationActions.ExecuteAsync(window, request, cancellation)), _ => { });
            server.Start();
            try
            {
                using var response = await Send(server.Port, JsonSerializer.Serialize(new { token = Token, command = "screenshot" }));
                Assert.True(response.RootElement.GetProperty("ok").GetBoolean());
                var result = response.RootElement.GetProperty("result");
                using var image = SKBitmap.Decode(Convert.FromBase64String(result.GetProperty("image").GetString()));
                Assert.Equal(new SKColor(0, 255, 0), image.GetPixel(10, 10));
                Assert.Equal(new SKColor(255, 0, 0), image.GetPixel(50, 25));
                Assert.Equal(new SKColor(0, 0, 255), image.GetPixel(50, 75));
                Assert.Null(viewer.Image);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    private sealed class ScreenshotViewer : OpenGlControlBase, IViewerScreenshot
    {
        public IImage Image { get; private set; }
        public Task<ViewerScreenshotFrame> CaptureFrameAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new ViewerScreenshotFrame(1, 2, new byte[]
                { 255, 0, 0, 255, 0, 0, 255, 255 }));
        public void SetScreenshotImage(IImage image) => Image = image;
        protected override void OnOpenGlRender(Avalonia.OpenGL.GlInterface gl, int fb) { }
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if (Image != null) context.DrawImage(Image, new Rect(Bounds.Size));
        }
    }

    [Fact]
    public async Task TcpRequestClicksControlOnUiThread()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(DockAutoHideTests.TestAppBuilder));
        await session.Dispatch(async () =>
        {
            var clicks = 0;
            var button = new Button { Content = "Click", Width = 100, Height = 40 };
            button.Click += (_, _) => clicks++;
            var window = new Window { Width = 300, Height = 200, Content = button };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            using var server = new AutomationServer(0, Token, async (request, cancellation) =>
            {
                return await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    cancellation.ThrowIfCancellationRequested();
                    return await AutomationActions.ExecuteAsync(window, request, cancellation);
                });
            }, _ => { });
            server.Start();
            try
            {
                using var response = await Send(server.Port, JsonSerializer.Serialize(new
                    { token = Token, command = "mouse.click", x = 150, y = 100 }));
                Assert.True(response.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(1, clicks);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    public static class ScreenshotAppBuilder
    {
        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<ScreenshotApp>()
            .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }

    public sealed class ScreenshotApp : Application
    {
        public override void Initialize() => Styles.Add(new FluentTheme());
    }

    private static async Task Run(Window window, object request)
    {
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(request));
        await AutomationActions.ExecuteAsync(window, json.RootElement, CancellationToken.None);
    }

    private static async Task<JsonDocument> Send(int port, string request)
    {
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port).WaitAsync(TimeSpan.FromSeconds(5));
        using var stream = client.GetStream();
        await stream.WriteAsync(Encoding.UTF8.GetBytes(request + "\n"));
        using var reader = new StreamReader(stream);
        var response = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
        return JsonDocument.Parse(response);
    }
}
