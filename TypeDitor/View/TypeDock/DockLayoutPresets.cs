using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using Dock.Model.Avalonia.Json;
using Dock.Model.Controls;
using Dock.Model.Core;
using TypeD.Models.Data;
using TypeD.Models.Data.SettingContexts;
using TypeD.Models.Interfaces;
using TypeDitor.View.Toolbars;

namespace TypeDitor.View.TypeDock
{
    internal sealed class DockLayoutPresets
    {
        public const string Original = "Original";

        private sealed class Snapshot
        {
            public string Layout { get; set; }
            public string HiddenPanelLocations { get; set; }
            public ToolbarLayout.State Toolbar { get; set; }
        }

        private readonly TypeDockFactory _factory;
        private readonly ISettingModel _settings;
        private readonly ToolbarLayout _toolbar;
        private readonly Dictionary<string, Snapshot> _presets;
        private readonly AvaloniaDockSerializer _serializer = new();

        public IRootDock Layout { get; private set; }
        public string Selected { get; private set; }
        public bool IsRestoring { get; private set; }
        public bool CanModify => Selected != Original;
        public IReadOnlyList<string> Names => new[] { Original }
            .Concat(_presets.Keys.OrderBy(name => name, StringComparer.OrdinalIgnoreCase)).ToArray();

        public event Action LayoutChanged;
        public event Action Changed;

        public DockLayoutPresets(TypeDockFactory factory, ISettingModel settings, IRootDock layout, ToolbarLayout toolbar = null)
        {
            _factory = factory;
            _settings = settings;
            _toolbar = toolbar;
            Layout = layout;
            var context = settings.GetContext<MainWindowSettingContext>(SettingLevel.User);
            _presets = JsonSerializer.Deserialize<Dictionary<string, Snapshot>>(context.DockLayoutPresets.Value)
                ?? throw new JsonException("Dock layout presets must be an object.");
            if (_presets.Keys.Any(name => string.IsNullOrWhiteSpace(name)
                    || string.Equals(name, Original, StringComparison.OrdinalIgnoreCase))
                || _presets.Values.Any(snapshot => snapshot == null || string.IsNullOrWhiteSpace(snapshot.Layout)))
                throw new JsonException("Dock layout presets contain invalid entries.");

            Selected = context.SelectedDockLayout.Value;
            if (Selected != Original && !_presets.ContainsKey(Selected ?? string.Empty))
            {
                Trace.TraceWarning($"The selected dock layout '{Selected}' no longer exists; selecting Original.");
                Selected = Original;
                PersistSelection();
            }
        }

        public void Create(string name)
        {
            name = name?.Trim();
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("Enter a layout name.", nameof(name));
            if (string.Equals(name, Original, StringComparison.OrdinalIgnoreCase)
                || _presets.Keys.Any(existing => string.Equals(existing, name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("A layout with that name already exists.", nameof(name));

            _presets.Add(name, Capture());
            Selected = name;
            PersistPresetsAndSelection();
            Changed?.Invoke();
        }

        public void Save()
        {
            EnsureModifiable();
            _presets[Selected] = Capture();
            PersistPresetsAndSelection();
            Changed?.Invoke();
        }

        public void Delete()
        {
            EnsureModifiable();
            var deleted = Selected;
            Select(Original);
            _presets.Remove(deleted);
            PersistPresetsAndSelection();
            Changed?.Invoke();
        }

        public void Select(string name)
        {
            if (name != Original && !_presets.ContainsKey(name ?? string.Empty))
                throw new ArgumentException("The selected layout does not exist.", nameof(name));
            Restore(name);
            Selected = name;
            PersistSelection();
            Changed?.Invoke();
        }

        public void Reset() => Restore(Selected);

        private void Restore(string name)
        {
            var snapshot = name == Original ? null : _presets[name];
            var next = snapshot == null
                ? _factory.CreateLayout()
                : _serializer.Deserialize<IRootDock>(snapshot.Layout)
                    ?? throw new JsonException($"The '{name}' dock layout is empty.");
            if (!_factory.IsLayoutValid(next))
                throw new JsonException($"The '{name}' dock layout does not contain a panel dock.");
            var toolbar = snapshot == null ? ToolbarLayout.CreateDefaultState() : snapshot.Toolbar;
            if (toolbar != null)
                ToolbarLayout.Validate(toolbar);

            IsRestoring = true;
            try
            {
                _factory.ReleaseLayout(Layout);
                _factory.HiddenPanelLocations = snapshot?.HiddenPanelLocations ?? "{}";
                Layout = _factory.InitializeLayout(next);
                LayoutChanged?.Invoke();
                if (toolbar != null)
                    _toolbar?.Apply(toolbar);

                var context = _settings.GetContext<MainWindowSettingContext>(SettingLevel.User);
                context.DockPanelLocations.Value = _factory.HiddenPanelLocations;
                context.DockLayout.Value = _serializer.Serialize(Layout);
                _settings.SetContext(context);
            }
            finally
            {
                IsRestoring = false;
            }
        }

        private Snapshot Capture() => new()
        {
            Layout = _serializer.Serialize(Layout),
            HiddenPanelLocations = _factory.HiddenPanelLocations,
            Toolbar = _toolbar?.Capture()
        };

        private void EnsureModifiable()
        {
            if (!CanModify)
                throw new InvalidOperationException("The Original layout cannot be changed or deleted.");
        }

        private void PersistSelection()
        {
            var context = _settings.GetContext<MainWindowSettingContext>(SettingLevel.User);
            context.SelectedDockLayout.Value = Selected;
            _settings.SetContext(context);
        }

        private void PersistPresetsAndSelection()
        {
            var context = _settings.GetContext<MainWindowSettingContext>(SettingLevel.User);
            context.DockLayoutPresets.Value = JsonSerializer.Serialize(_presets);
            context.SelectedDockLayout.Value = Selected;
            _settings.SetContext(context);
        }
    }
}
