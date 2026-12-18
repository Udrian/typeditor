using System.Text.Json;
using TypeD.Models.Interfaces;
using TypeD.View.Viewer;

namespace TypeDitor.Commands;

internal static class EditorCommandPayloads
{
    private sealed record CameraPosition(double X, double Y, double Zoom);

    internal static object Empty(JsonElement payload)
    {
        ValidateFields(payload);
        return null;
    }

    internal static IEnumerable<IDisposable> RegisterHistory(IEditorCommandRegistry registry, ICommandHistoryModel history)
    {
        yield return registry.RegisterJson("edit.undo", "Undo", "Undo the latest reversible command.",
            "global", "Ctrl+Z", _ => history.Undo(), Empty, _ => history.CanUndo);
        yield return registry.RegisterJson("edit.redo", "Redo", "Redo the next command in history.",
            "global", "Ctrl+Shift+Z", _ => history.Redo(), Empty, _ => history.CanRedo);
    }

    internal static IDisposable RegisterCamera(IEditorCommandRegistry registry, IViewerCameraModel cameras)
    {
        return registry.RegisterJson("viewer.set-camera", "Set camera position",
            "Set the viewer camera position and zoom.", "global", null,
            parameter =>
            {
                var position = (CameraPosition)parameter;
                cameras.Camera.Set(position.X, position.Y, position.Zoom);
            },
            ParseCamera,
            parameter => cameras.Camera != null && parameter is CameraPosition);
    }

    private static object ParseCamera(JsonElement payload)
    {
        ValidateFields(payload, "x", "y", "zoom");
        var x = Number(payload, "x");
        var y = Number(payload, "y");
        var zoom = Number(payload, "zoom");
        if (zoom < ViewerCamera.MinZoom || zoom > ViewerCamera.MaxZoom)
            throw new ArgumentException($"Camera zoom must be between {ViewerCamera.MinZoom} and {ViewerCamera.MaxZoom}.");
        return new CameraPosition(x, y, zoom);
    }

    private static double Number(JsonElement payload, string name)
    {
        if (!payload.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number
            || !value.TryGetDouble(out var number) || !double.IsFinite(number))
            throw new ArgumentException($"Payload '{name}' must be a finite number.");
        return number;
    }

    private static void ValidateFields(JsonElement payload, params string[] allowed)
    {
        if (payload.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("The command payload must be a JSON object.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in payload.EnumerateObject())
        {
            if (!allowed.Contains(field.Name, StringComparer.Ordinal) || !seen.Add(field.Name))
                throw new ArgumentException($"Unexpected or duplicate payload field '{field.Name}'.");
        }
    }
}
