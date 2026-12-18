using System.Text.Json;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TypeD.View.Viewer;
using TypeD.Models.Interfaces;
using TypeD.ViewModel;

namespace TypeDitor.Automation;

internal static class AutomationActions
{
    private static readonly SemaphoreSlim Operations = new(1, 1);

    internal static async Task<object> ExecuteAsync(IClassicDesktopStyleApplicationLifetime desktop, JsonElement request, CancellationToken cancellationToken)
    {
        await Operations.WaitAsync(cancellationToken);
        try
        {
            return await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var window = SelectWindow(desktop.Windows);
                if (RequiredString(request, "command") == "command.execute" && window != desktop.MainWindow)
                    throw new InvalidOperationException("Close the editor dialog or floating window before executing commands.");
                return await ExecuteAsync(window, request, cancellationToken);
            });
        }
        finally { Operations.Release(); }
    }

    internal static Window SelectWindow(IEnumerable<Window> windows)
    {
        var visible = windows.Where(window => window.IsVisible).ToArray();
        var available = visible.Where(window => window.IsEnabled
            && !visible.Any(other => other.IsDialog && other.Owner == window)).ToArray();
        return available.LastOrDefault(window => window.IsActive) ?? available.LastOrDefault()
            ?? throw new InvalidOperationException("No visible, enabled editor window is available.");
    }

    internal static Task<object> ExecuteAsync(Window window, JsonElement request, CancellationToken cancellationToken)
    {
        var command = RequiredString(request, "command");
        return command switch
        {
            "screenshot" => ScreenshotAsync(window, cancellationToken),
            "mouse.click" => ClickAsync(window, request, cancellationToken),
            "key.press" => KeyPressAsync(window, request, cancellationToken),
            "text.input" => Task.FromResult(TextInput(window, request)),
            "command.execute" => Task.FromResult(ExecuteCommand(request)),
            _ => throw new ArgumentException($"Unknown automation command '{command}'.")
        };
    }

    private static object ExecuteCommand(JsonElement request)
    {
        var id = RequiredString(request, "id");
        if (!request.TryGetProperty("payload", out var payload))
            throw new ArgumentException("'payload' is required.");
        var registry = ViewModelBase.ResourceModel?.Get<IEditorCommandRegistry>()
            ?? throw new InvalidOperationException("The editor command registry is unavailable.");
        registry.ExecuteJson(id, payload);
        return new { id, executed = true };
    }

    private static async Task<object> ScreenshotAsync(Window window, CancellationToken cancellationToken)
    {
        var size = PixelSize.FromSize(window.ClientSize, window.RenderScaling);
        if (size.Width <= 0 || size.Height <= 0)
            throw new InvalidOperationException("The active window has no drawable area.");
        var controls = window.GetVisualDescendants().OfType<OpenGlControlBase>()
            .Where(control => control.IsEffectivelyVisible).ToArray();
        if (controls.Any(control => control is not IViewerScreenshot))
            throw new InvalidOperationException("An active OpenGL control does not support screenshot capture.");

        var viewers = controls.Cast<IViewerScreenshot>().ToArray();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        ViewerScreenshotFrame[] frames;
        try
        {
            frames = await Task.WhenAll(viewers.Select(viewer => viewer.CaptureFrameAsync(timeout.Token))).WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("An OpenGL viewer did not render a screenshot frame in time.");
        }
        var images = new List<WriteableBitmap>();
        try
        {
            if (size != PixelSize.FromSize(window.ClientSize, window.RenderScaling)
                || controls.Any(control => !control.IsEffectivelyVisible || TopLevel.GetTopLevel(control) != window))
                throw new InvalidOperationException("The window or viewer changed while its screenshot was being captured.");
            for (var i = 0; i < viewers.Length; i++)
            {
                var frame = frames[i];
                if (frame.Width <= 0 || frame.Height <= 0
                    || frame.Pixels == null || frame.Pixels.Length != checked(frame.Width * frame.Height * 4))
                    throw new InvalidOperationException("An OpenGL viewer returned an invalid screenshot frame.");
                var image = new WriteableBitmap(new PixelSize(frame.Width, frame.Height), new Vector(96, 96),
                    PixelFormat.Rgba8888, AlphaFormat.Premul);
                images.Add(image);
                using (var buffer = image.Lock())
                    for (var row = 0; row < frame.Height; row++)
                        Marshal.Copy(frame.Pixels, row * frame.Width * 4,
                            IntPtr.Add(buffer.Address, row * buffer.RowBytes), frame.Width * 4);
                viewers[i].SetScreenshotImage(image);
            }
            using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96) * window.RenderScaling);
            bitmap.Render(window);
            using var output = new MemoryStream();
            bitmap.Save(output, PngBitmapEncoderOptions.Default);
            return new { format = "png", width = size.Width, height = size.Height, scale = window.RenderScaling,
                image = Convert.ToBase64String(output.ToArray()), warnings = Array.Empty<string>() };
        }
        finally
        {
            foreach (var viewer in viewers) viewer.SetScreenshotImage(null);
            foreach (var image in images) image.Dispose();
        }
    }

    private static async Task<object> ClickAsync(Window window, JsonElement request, CancellationToken cancellationToken)
    {
        var x = RequiredNumber(request, "x");
        var y = RequiredNumber(request, "y");
        if (x < 0 || y < 0 || x >= window.ClientSize.Width || y >= window.ClientSize.Height)
            throw new ArgumentException("Mouse coordinates must be within the active window client area.");
        var button = request.TryGetProperty("button", out _) ? RequiredString(request, "button") : "left";
        var (down, up, pressed, mouseButton) = button switch
        {
            "left" => (PointerUpdateKind.LeftButtonPressed, PointerUpdateKind.LeftButtonReleased, RawInputModifiers.LeftMouseButton, MouseButton.Left),
            "right" => (PointerUpdateKind.RightButtonPressed, PointerUpdateKind.RightButtonReleased, RawInputModifiers.RightMouseButton, MouseButton.Right),
            "middle" => (PointerUpdateKind.MiddleButtonPressed, PointerUpdateKind.MiddleButtonReleased, RawInputModifiers.MiddleMouseButton, MouseButton.Middle),
            _ => throw new ArgumentException("Mouse button must be left, right, or middle.")
        };
        var point = new Point(x, y);
        var modifiers = Modifiers(request);
        var target = window.InputHitTest(point)
            ?? throw new InvalidOperationException("No input element exists at those coordinates.");
        var timestamp = (ulong)Environment.TickCount64;
        using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        target.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, target, pointer, window, point,
            timestamp, new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other), modifiers));
        pointer.Capture(target);
        try
        {
            target.RaiseEvent(new PointerPressedEventArgs(target, pointer, window, point, timestamp,
                new PointerPointProperties(pressed, down), modifiers));
            await WaitForFrameAsync(window, cancellationToken);
        }
        finally
        {
            var releaseTarget = pointer.Captured ?? target;
            releaseTarget.RaiseEvent(new PointerReleasedEventArgs(releaseTarget, pointer, window, point, timestamp + 1,
                new PointerPointProperties(RawInputModifiers.None, up), modifiers, mouseButton));
            pointer.Capture(null);
        }
        if (window.IsVisible)
            await WaitForFrameAsync(window, cancellationToken);
        return new { };
    }

    private static async Task<object> KeyPressAsync(Window window, JsonElement request, CancellationToken cancellationToken)
    {
        var name = RequiredString(request, "key");
        if (!Enum.TryParse<Key>(name, true, out var key) || !Enum.IsDefined(key) || key == Key.None)
            throw new ArgumentException("Unknown Avalonia key.");
        var target = GetKeyboardTarget(window);
        var modifiers = Modifiers(request);
        var down = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Source = target, Key = key, KeyModifiers = modifiers };
        for (var current = target as Visual; current != null && !down.Handled; current = current.GetVisualParent())
            foreach (var binding in ((current as IInputElement)?.KeyBindings ?? []).ToArray())
            {
                binding.TryHandle(down);
                if (down.Handled) break;
            }
        try
        {
            target.RaiseEvent(down);
            await WaitForFrameAsync(window, cancellationToken);
        }
        finally
        {
            target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Source = target, Key = key, KeyModifiers = modifiers });
        }
        return new { };
    }

    private static async Task WaitForFrameAsync(Window window, CancellationToken cancellationToken)
    {
        var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.RequestAnimationFrame(_ => window.RequestAnimationFrame(_ => rendered.TrySetResult()));
        var timeout = Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        if (await Task.WhenAny(rendered.Task, timeout) != rendered.Task)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("The active window did not render an input frame.");
        }
    }

    private static object TextInput(Window window, JsonElement request)
    {
        var text = RequiredString(request, "text");
        var target = GetKeyboardTarget(window);
        target.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Source = target, Text = text });
        return new { };
    }

    private static IInputElement GetKeyboardTarget(Window window)
    {
        var target = window.FocusManager?.GetFocusedElement();
        if (target is not Visual focused || TopLevel.GetTopLevel(focused) != window)
            throw new InvalidOperationException("No control in the active window has keyboard focus.");
        return target;
    }

    private static KeyModifiers Modifiers(JsonElement request)
    {
        if (!request.TryGetProperty("modifiers", out var values)) return KeyModifiers.None;
        if (values.ValueKind != JsonValueKind.Array) throw new ArgumentException("Modifiers must be an array.");
        var result = KeyModifiers.None;
        foreach (var value in values.EnumerateArray())
        {
            result |= value.ValueKind == JsonValueKind.String ? value.GetString() switch
            {
                "ctrl" => KeyModifiers.Control,
                "shift" => KeyModifiers.Shift,
                "alt" => KeyModifiers.Alt,
                "meta" => KeyModifiers.Meta,
                _ => throw new ArgumentException("Unknown modifier.")
            } : throw new ArgumentException("Modifiers must be strings.");
        }
        return result;
    }

    private static string RequiredString(JsonElement request, string name)
    {
        if (!request.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String
            || string.IsNullOrEmpty(value.GetString()))
            throw new ArgumentException($"'{name}' must be a non-empty string.");
        return value.GetString();
    }

    private static double RequiredNumber(JsonElement request, string name)
    {
        if (!request.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number
            || !value.TryGetDouble(out var number) || !double.IsFinite(number))
            throw new ArgumentException($"'{name}' must be a finite number.");
        return number;
    }
}
