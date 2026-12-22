using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using TypeD.Models.Data;
using TypeD.Models.Data.SettingContexts;
using TypeD.Models.Interfaces;
using TypeD.View;

namespace TypeDitor.View.Toolbars
{
    internal sealed class ToolbarLayout
    {
        internal sealed class Location
        {
            public string PanelId { get; set; }
            public bool Bottom { get; set; }
        }

        internal sealed class State
        {
            public string Order { get; set; } = string.Empty;
            public Dictionary<string, int> Rows { get; set; } = new();
            public string[] HiddenGroups { get; set; } = Array.Empty<string>();
            public Dictionary<string, Location> Locations { get; set; } = new();
        }

        public static State CreateDefaultState() => new()
        {
            Locations = new Dictionary<string, Location>
            {
                ["Graph"] = new Location { PanelId = "typed_graph", Bottom = true },
                ["Animation Control"] = new Location { PanelId = "typed_timeline", Bottom = false },
                ["Animation Timeline"] = new Location { PanelId = "typed_timeline", Bottom = false }
            }
        };

        private sealed class PanelHost
        {
            public Control Content { get; init; }
            public Border Root { get; init; }
            public ToolbarPanel Top { get; init; }
            public ToolbarPanel Bottom { get; init; }
        }

        private readonly ToolbarPanel _panel;
        private readonly ISettingModel _settings;
        private readonly Dictionary<string, PanelHost> _hosts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Control> _groups = new(StringComparer.Ordinal);
        private string[] _defaultOrder;
        private State _state;
        private Border _preview;

        public IEnumerable<Control> Groups => _defaultOrder.Select(name => _groups[name]);

        public ToolbarLayout(ToolbarPanel panel, ISettingModel settings)
        {
            _panel = panel;
            _settings = settings;
            Configure(panel);
        }

        public Control PanelContent(TypeD.View.Panel panel)
        {
            if (_hosts.TryGetValue(panel.ID, out var existing) && ReferenceEquals(existing.Content, panel.PanelView))
                return existing.Root;

            var top = new ToolbarPanel();
            var bottom = new ToolbarPanel();
            Configure(top);
            Configure(bottom);
            DockPanel.SetDock(top, Avalonia.Controls.Dock.Top);
            DockPanel.SetDock(bottom, Avalonia.Controls.Dock.Bottom);
            var root = new Border
            {
                BorderThickness = new Thickness(1),
                BorderBrush = Brushes.Transparent,
                Child = new DockPanel { Children = { top, bottom, panel.PanelView } }
            };
            if (existing != null)
            {
                foreach (var group in existing.Top.Children.Concat(existing.Bottom.Children).ToArray())
                {
                    var source = (ToolbarPanel)group.Parent;
                    source.Children.Remove(group);
                    (ReferenceEquals(source, existing.Top) ? top : bottom).Children.Add(group);
                }
            }
            _hosts[panel.ID] = new PanelHost { Content = panel.PanelView, Root = root, Top = top, Bottom = bottom };
            if (_state != null)
                Apply(_state, persist: false);
            return root;
        }

        public void Initialize()
        {
            _defaultOrder = _panel.Children.Select(child => (string)child.Tag).ToArray();
            foreach (var child in _panel.Children)
                _groups.Add((string)child.Tag, child);
            Apply(Capture(), persist: false);
        }

        public void RemovePanel(string panelId)
        {
            if (!_hosts.Remove(panelId) || _state == null)
                return;
            Apply(_state, persist: false);
        }

        public State Capture()
        {
            var context = _settings.GetContext<MainWindowSettingContext>(SettingLevel.User);
            var state = new State
            {
                Order = context.ToolbarGroupOrder.Value ?? string.Empty,
                Rows = JsonSerializer.Deserialize<Dictionary<string, int>>(context.ToolbarGroupRows.Value)
                    ?? throw new JsonException("The toolbar group rows setting must be an object."),
                HiddenGroups = JsonSerializer.Deserialize<string[]>(context.HiddenToolbarGroups.Value)
                    ?? throw new JsonException("The hidden toolbar groups setting must be an array."),
                Locations = context.ToolbarGroupLocations.Value == string.Empty
                    ? CreateDefaultState().Locations
                    : JsonSerializer.Deserialize<Dictionary<string, Location>>(context.ToolbarGroupLocations.Value)
                        ?? throw new JsonException("The toolbar group locations setting must be an object.")
            };
            Validate(state);
            return state;
        }

        public void Apply(State state, bool persist = true)
        {
            Validate(state);
            state = new State
            {
                Order = state.Order,
                Rows = new Dictionary<string, int>(state.Rows),
                HiddenGroups = state.HiddenGroups.ToArray(),
                Locations = state.Locations.ToDictionary(entry => entry.Key,
                    entry => new Location { PanelId = entry.Value.PanelId, Bottom = entry.Value.Bottom })
            };
            var defaultOrder = _defaultOrder ?? throw new InvalidOperationException("The toolbar has not been initialized.");
            var order = state.Order.Split(';', StringSplitOptions.RemoveEmptyEntries);
            var groups = _groups.Values
                .OrderBy(child => Array.IndexOf(order, (string)child.Tag) is var index && index >= 0 ? index : int.MaxValue)
                .ThenBy(child => Array.IndexOf(defaultOrder, (string)child.Tag))
                .ToArray();

            foreach (var group in groups)
                ((Avalonia.Controls.Panel)group.Parent).Children.Remove(group);
            foreach (var group in groups)
            {
                var name = (string)group.Tag;
                var target = state.Locations.TryGetValue(name, out var location) && _hosts.TryGetValue(location.PanelId, out var host)
                    ? location.Bottom ? host.Bottom : host.Top
                    : _panel;
                target.Children.Add(group);
                group.IsVisible = !state.HiddenGroups.Contains(name, StringComparer.Ordinal);
            }
            foreach (var panel in Panels())
                panel.SetRows(state.Rows);
            _state = state;
            if (persist)
                Persist();
        }

        public static void Validate(State state)
        {
            if (state == null || state.Order == null || state.Rows == null || state.HiddenGroups == null
                || state.Locations == null || state.HiddenGroups.Any(name => name == null)
                || state.Locations.Any(entry => entry.Value == null || string.IsNullOrWhiteSpace(entry.Value.PanelId)))
                throw new JsonException("The saved toolbar layout is invalid.");
        }

        public void ToggleVisibility(Control group)
        {
            var hidden = new HashSet<string>(_state.HiddenGroups, StringComparer.Ordinal);
            var name = (string)group.Tag;
            if (!hidden.Add(name))
                hidden.Remove(name);
            _state.HiddenGroups = hidden.ToArray();
            group.IsVisible = !hidden.Contains(name);
            Persist();
        }

        public void MoveTo(Control group, string panelId, bool bottom)
        {
            var name = (string)group.Tag;
            if (panelId == null)
                _state.Locations.Remove(name);
            else
                _state.Locations[name] = new Location { PanelId = panelId, Bottom = bottom };
            _state.Rows[name] = 0;
            Apply(_state);
        }

        private void Configure(ToolbarPanel panel)
        {
            panel.LayoutChanged = SavePosition;
            panel.GroupDragMoved = PreviewDrag;
            panel.GroupDragFinished = FinishDrag;
            panel.GroupDragCanceled = ClearPreview;
        }

        private IEnumerable<ToolbarPanel> Panels() =>
            new[] { _panel }.Concat(_hosts.Values.SelectMany(host => new[] { host.Top, host.Bottom }));

        private void SavePosition(IReadOnlyList<string> order, IReadOnlyDictionary<string, int> rows)
        {
            var names = new HashSet<string>(order, StringComparer.Ordinal);
            var all = _state.Order.Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Concat(_defaultOrder).Distinct(StringComparer.Ordinal).ToList();
            var index = all.FindIndex(names.Contains);
            all.RemoveAll(names.Contains);
            all.InsertRange(index < 0 ? all.Count : index, order);
            _state.Order = string.Join(';', all);
            foreach (var row in rows)
                _state.Rows[row.Key] = row.Value;
            Persist();
        }

        private bool PreviewDrag(Control group, PointerEventArgs e)
        {
            ClearPreview();
            var target = FindTarget(group, e);
            if (target.host != null)
            {
                _preview = target.host.Root;
                _preview.BorderBrush = Brushes.DodgerBlue;
                _preview.BorderThickness = target.bottom ? new Thickness(1, 1, 1, 3) : new Thickness(1, 3, 1, 1);
            }
            else if (target.panel != null)
                target.panel.ShowDropPreview(target.point);
            return true;
        }

        private bool FinishDrag(Control group, PointerEventArgs e)
        {
            ClearPreview();
            var source = (ToolbarPanel)group.Parent;
            var target = FindTarget(group, e);
            if (target.panel == null)
                return true;
            var position = target.point;
            if (!ReferenceEquals(source, target.panel))
            {
                var visible = target.panel.Children.Where(child => child.IsVisible).ToArray();
                var insert = target.panel.Children.Count;
                var row = 0;
                if (visible.Length > 0)
                {
                    var closest = visible.OrderBy(child => Math.Abs(position.Y - child.Bounds.Center.Y)).First();
                    var line = visible.Where(child => child.Bounds.Y == closest.Bounds.Y)
                        .OrderBy(child => child.Bounds.X).ToArray();
                    var before = line.FirstOrDefault(child => position.X < child.Bounds.Center.X);
                    insert = before == null ? target.panel.Children.IndexOf(line[^1]) + 1 : target.panel.Children.IndexOf(before);
                    _state.Rows.TryGetValue((string)closest.Tag, out row);
                }
                source.Children.Remove(group);
                target.panel.Children.Insert(insert, group);
                var name = (string)group.Tag;
                if (target.id == null)
                    _state.Locations.Remove(name);
                else
                    _state.Locations[name] = new Location { PanelId = target.id, Bottom = target.bottom };
                _state.Rows[name] = row;
                target.panel.SetRows(_state.Rows);
                SavePosition(target.panel.Children.Select(child => (string)child.Tag).ToArray(),
                    target.panel.Children.ToDictionary(child => (string)child.Tag, child => _state.Rows.GetValueOrDefault((string)child.Tag)));
                return true;
            }
            target.panel.MoveGroup(group, position);
            return true;
        }

        private (ToolbarPanel panel, PanelHost host, string id, bool bottom, Point point) FindTarget(Control group, PointerEventArgs e)
        {
            var source = e.Source as Visual;
            var sourceTop = source == null ? null : TopLevel.GetTopLevel(source);
            if (sourceTop == null)
                return default;
            var screen = sourceTop.PointToScreen(e.GetPosition(sourceTop));

            bool Position(Control control, out Point point)
            {
                point = default;
                var top = TopLevel.GetTopLevel(control);
                if (top == null || !control.IsEffectivelyVisible)
                    return false;
                var origin = control.TranslatePoint(default, top);
                if (!origin.HasValue)
                    return false;
                point = top.PointToClient(screen) - origin.Value;
                return true;
            }

            var mainTop = TopLevel.GetTopLevel(_panel);
            (ToolbarPanel panel, PanelHost host, string id, bool bottom, Point point) FindHost(bool floating)
            {
                foreach (var (id, host) in _hosts)
                {
                    if ((TopLevel.GetTopLevel(host.Root) != mainTop) != floating
                        || !Position(host.Root, out var point) || !new Rect(host.Root.Bounds.Size).Contains(point))
                        continue;
                    var bottom = point.Y >= host.Root.Bounds.Height / 2;
                    var panel = bottom ? host.Bottom : host.Top;
                    if (!Position(panel, out var panelPoint))
                        continue;
                    panelPoint = new Point(panelPoint.X, Math.Clamp(panelPoint.Y, 0, Math.Max(0, panel.Bounds.Height - 1)));
                    return (panel, host, id, bottom, panelPoint);
                }
                return default;
            }

            var floatingTarget = FindHost(true);
            if (floatingTarget.panel != null && TopLevel.GetTopLevel(floatingTarget.host.Root) != sourceTop)
                return floatingTarget;
            if (group.Parent is ToolbarPanel sourcePanel && Position(sourcePanel, out var sourcePoint)
                && sourcePoint.X >= 0 && sourcePoint.X <= sourcePanel.Bounds.Width
                && ((sourcePoint.Y >= -20 && sourcePoint.Y < 0)
                    || (sourcePoint.Y >= sourcePanel.Bounds.Height && sourcePoint.Y <= sourcePanel.Bounds.Height + 20)))
                return (sourcePanel, null, null, false, sourcePoint);

            if (floatingTarget.panel != null)
                return floatingTarget;
            if (Position(_panel, out var mainPoint) && new Rect(_panel.Bounds.Size).Contains(mainPoint))
                return (_panel, null, null, false, mainPoint);
            return FindHost(false);
        }

        private void ClearPreview()
        {
            if (_preview != null)
            {
                _preview.BorderBrush = Brushes.Transparent;
                _preview.BorderThickness = new Thickness(1);
            }
            _preview = null;
            foreach (var panel in Panels())
                panel.ShowDropPreview(null);
        }

        private void Persist()
        {
            var context = _settings.GetContext<MainWindowSettingContext>(SettingLevel.User);
            context.ToolbarGroupOrder.Value = _state.Order;
            context.ToolbarGroupRows.Value = JsonSerializer.Serialize(_state.Rows);
            context.HiddenToolbarGroups.Value = JsonSerializer.Serialize(_state.HiddenGroups);
            context.ToolbarGroupLocations.Value = JsonSerializer.Serialize(_state.Locations);
            _settings.SetContext(context);
        }
    }
}
