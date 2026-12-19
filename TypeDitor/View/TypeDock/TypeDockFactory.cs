using Dock.Model.Avalonia;
using Dock.Model.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Core;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Interfaces;

namespace TypeDitor.View.TypeDock
{
    internal sealed class TypeDockFactory : Factory
    {
        private IResourceModel ResourceModel { get; set; }
        private IPanelModel PanelModel { get; set; }
        private IHookModel HookModel { get; set; }

        private const string CenterDockId = "typed_main_center";
        private readonly Dictionary<string, Tool> _tools = new(StringComparer.Ordinal);
        private readonly Dictionary<string, HiddenPanelLocation> _hiddenPanelLocations = new(StringComparer.Ordinal);
        private IRootDock _layout;
        private bool _releasingLayout;

        private sealed class HiddenPanelLocation
        {
            public string DockId { get; set; }
            public int Index { get; set; }
        }

        public string HiddenPanelLocations
        {
            get => JsonSerializer.Serialize(_hiddenPanelLocations);
            set
            {
                _hiddenPanelLocations.Clear();
                if (string.IsNullOrWhiteSpace(value))
                    return;

                try
                {
                    var locations = JsonSerializer.Deserialize<Dictionary<string, HiddenPanelLocation>>(value);
                    if (locations != null)
                    {
                        foreach (var location in locations)
                            _hiddenPanelLocations[location.Key] = location.Value;
                    }
                }
                catch (JsonException exception)
                {
                    Trace.TraceError($"Could not restore hidden panel locations: {exception}");
                }
            }
        }

        public event Action HiddenPanelLocationsChanged;
        public Func<TypeD.View.Panel, Avalonia.Controls.Control> PanelContentFactory { get; set; }
        public Action<string> PanelContentRemoved { get; set; }

        public TypeDockFactory(IResourceModel resourceModel) : this(resourceModel, "{}")
        {
        }

        public TypeDockFactory(IResourceModel resourceModel, string hiddenPanelLocations) : base()
        {
            ResourceModel = resourceModel;
            PanelModel = ResourceModel.Get<IPanelModel>();
            HookModel = ResourceModel.Get<IHookModel>();
            HiddenPanelLocations = hiddenPanelLocations;

            HookModel.AddHook<PanelStatusChangedHook>(OnPanelStatusChanged);
            HookModel.AddHook<PanelRevealRequestedHook>(OnPanelRevealRequested);
            DockableClosed += OnDockableClosed;
        }

        private void OnPanelRevealRequested(PanelRevealRequestedHook hook)
        {
            var tool = hook.Panel == null ? null : FindTool(hook.Panel.ID);
            if (tool != null && _layout?.HiddenDockables?.Contains(tool) == true)
                RestorePanel(tool);
            ActivatePanelTool(tool);
        }

        private void OnDockableClosed(object sender, Dock.Model.Core.Events.DockableClosedEventArgs args)
        {
            if (_releasingLayout)
                return;
            var panel = PanelModel.GetPanels().FirstOrDefault(p => p.ID == args.Dockable?.Id);
            if (panel?.Open != true)
                return;

            PanelModel.SetPanelStatusWithoutNotify(panel.ID, false);
            HookModel.Shoot(new PanelStatusChangedHook() { Panel = panel, Status = PanelStatusChangedHook.PanelStatus.ClosedByUser });
        }

        private void OnPanelStatusChanged(PanelStatusChangedHook hook)
        {
            if (hook.Panel == null)
                return;
            if (hook.Status == PanelStatusChangedHook.PanelStatus.Opened || hook.Status == PanelStatusChangedHook.PanelStatus.Attached)
            {
                var tool = FindTool(hook.Panel.ID);
                if (tool == null)
                {
                    AddPanel(hook.Panel);
                    tool = FindTool(hook.Panel.ID);
                }
                else if (hook.Status == PanelStatusChangedHook.PanelStatus.Opened
                    && _layout?.HiddenDockables?.Contains(tool) == true)
                    RestorePanel(tool);

                if (hook.Status == PanelStatusChangedHook.PanelStatus.Opened)
                    ActivatePanelTool(tool);
            }
            else if (hook.Status == PanelStatusChangedHook.PanelStatus.Closed)
            {
                HidePanel(hook.Panel.ID);
            }
            else if (hook.Status == PanelStatusChangedHook.PanelStatus.Detached)
            {
                RemovePanel(hook.Panel.ID);
            }
        }

        private void ActivatePanelTool(Tool tool)
        {
            if (tool == null || tool.Owner is not IDock)
                return;

            if (IsDockablePinned(tool))
            {
                PreviewPinnedDockable(tool);
                return;
            }

            SetActiveDockable(tool);
            if (FindRoot(tool)?.Window != null)
                ActivateWindow(tool);
        }

        private void HidePanel(string panelId)
        {
            var tool = FindTool(panelId);
            if (tool?.Owner is not IDock owner || _layout?.HiddenDockables?.Contains(tool) == true)
                return;

            var index = owner.VisibleDockables?.IndexOf(tool) ?? -1;
            if (index >= 0)
            {
                _hiddenPanelLocations[panelId] = new HiddenPanelLocation { DockId = owner.Id, Index = index };
                HiddenPanelLocationsChanged?.Invoke();
            }
            var floatingRoot = FindRoot(owner, _ => true) is IRootDock { Window: not null };
            HideDockable(tool);
            if (floatingRoot)
                CollapseDock(owner);
        }

        private void RestorePanel(Tool tool)
        {
            RestoreDockable(tool);
            _hiddenPanelLocations.TryGetValue(tool.Id, out var location);
            var owner = location == null
                ? null
                : EnumerateDockables(_layout).OfType<IDock>().FirstOrDefault(dock => dock.Id == location.DockId);

            if (owner == null)
            {
                var panel = PanelModel.GetPanels().FirstOrDefault(panel => panel.ID == tool.Id);
                if (panel != null)
                    owner = FindToolDock(panel.DefaultDockPosition) ?? CreateToolDockAtDefaultPosition(panel.DefaultDockPosition);
            }

            if (owner != null)
            {
                var visibleDockables = owner.VisibleDockables;
                var currentIndex = visibleDockables?.IndexOf(tool) ?? -1;
                if (currentIndex < 0)
                {
                    if (tool.Owner is IDock currentOwner && currentOwner.VisibleDockables?.Contains(tool) == true)
                        RemoveDockable(tool, collapse: false);
                    var targetIndex = visibleDockables?.Count ?? 0;
                    targetIndex = Math.Clamp(location?.Index ?? targetIndex, 0, targetIndex);
                    InsertDockable(owner, tool, targetIndex);
                }
                else if (location != null && currentIndex != location.Index && location.Index < visibleDockables.Count)
                {
                    MoveDockable(owner, tool, visibleDockables[location.Index]);
                }
            }

            if (_hiddenPanelLocations.Remove(tool.Id))
                HiddenPanelLocationsChanged?.Invoke();
        }

        public void AddPanel(TypeD.View.Panel panel)
        {
            var tool = CreatePanelTool(panel);
            if (_layout == null)
                return;

            _hiddenPanelLocations.TryGetValue(panel.ID, out var savedLocation);
            var targetDock = savedLocation == null
                ? null
                : EnumerateDockables(_layout).OfType<IDock>().FirstOrDefault(dock => dock.Id == savedLocation.DockId);
            targetDock ??= FindToolDock(panel.DefaultDockPosition) ?? CreateToolDockAtDefaultPosition(panel.DefaultDockPosition);
            AddDockable(targetDock, tool);
            if (savedLocation != null)
            {
                var visibleDockables = targetDock.VisibleDockables;
                var currentIndex = visibleDockables.IndexOf(tool);
                if (savedLocation.Index >= 0 && savedLocation.Index < currentIndex)
                    MoveDockable(targetDock, tool, visibleDockables[savedLocation.Index]);
                if (_hiddenPanelLocations.Remove(panel.ID))
                    HiddenPanelLocationsChanged?.Invoke();
            }
            PanelModel.SetPanelStatusWithoutNotify(panel.ID, true);
        }

        public void RemovePanel(string panelId)
        {
            var tool = FindTool(panelId);
            if (tool?.Owner is IDock)
                RemoveDockable(tool, collapse: true);

            _tools.Remove(panelId);
            PanelContentRemoved?.Invoke(panelId);
            if (_hiddenPanelLocations.Remove(panelId))
                HiddenPanelLocationsChanged?.Invoke();
        }

        public IRootDock InitializeLayout(IRootDock layout)
        {
            var panels = PanelModel.GetPanels();
            _layout = layout;
            _tools.Clear();
            
            // Validate that the layout has the required dock structure
            if (!IsLayoutValid(layout))
            {
                // If layout is invalid, create a fresh one
                layout = CreateLayout();
                _layout = layout;
            }
            
            // The serializer restores plain lists; Dock's controls need collection notifications.
            foreach (var dockable in EnumerateDockables(layout).ToList())
            {
                if (dockable is IDock dock)
                    dock.VisibleDockables = ObservableDockables(dock.VisibleDockables);
                if (dockable is IRootDock root)
                {
                    root.LeftPinnedDockables = ObservableDockables(root.LeftPinnedDockables);
                    root.RightPinnedDockables = ObservableDockables(root.RightPinnedDockables);
                    root.TopPinnedDockables = ObservableDockables(root.TopPinnedDockables);
                    root.BottomPinnedDockables = ObservableDockables(root.BottomPinnedDockables);
                }
            }

            InitLayout(layout);

            foreach (var staleTool in EnumerateDockables(layout)
                         .OfType<Tool>()
                         .Where(tool => !panels.Any(p => p.ID == tool.Id))
                         .ToList())
            {
                RemovePanel(staleTool.Id);
            }

            foreach (var panel in panels)
            {
                var existing = FindTool(panel.ID);
                if (existing != null)
                {
                    PanelModel.SetPanelStatusWithoutNotify(panel.ID, existing.IsOpen || IsDockablePinned(existing));
                    existing.Content = PanelContentFactory?.Invoke(panel) ?? panel.PanelView;
                    _tools[panel.ID] = existing;
                }
                else
                {
                    AddPanel(panel);
                }
            }
            return layout;
        }

        public void ReleaseLayout(IRootDock layout)
        {
            if (layout == null)
                return;

            _releasingLayout = true;
            try
            {
                var tools = EnumerateDockables(layout).OfType<Tool>().ToList();
                foreach (var tool in tools)
                    tool.Content = null;
                foreach (var window in layout.Windows?.ToArray() ?? Array.Empty<IDockWindow>())
                    window.Exit();
            }
            finally
            {
                _releasingLayout = false;
            }
        }

        private IList<IDockable> ObservableDockables(IList<IDockable> dockables)
        {
            return dockables == null || dockables is INotifyCollectionChanged
                ? dockables
                : CreateList(dockables.ToArray());
        }

        public bool IsLayoutValid(IRootDock layout)
        {
            if (layout == null)
                return false;

            // Check if the layout contains at least one tool dock
            var hasToolDock = FindDockable(layout, dockable => dockable is IToolDock) is IToolDock;
            return hasToolDock;
        }

        public override IRootDock CreateLayout()
        {
            _tools.Clear();
            var panels = PanelModel.GetPanels();
            foreach(var panel in panels)
            {
                CreatePanelTool(panel);
            }

            if (HasDefaultLayoutPanels(panels))
                return CreateDefaultLayout(panels);

            var leftTools = panels
                .Where(panel => panel.DefaultDockPosition == Alignment.Left)
                .Select(panel => _tools[panel.ID])
                .ToList();
            var bottomTools = panels
                .Where(panel => panel.DefaultDockPosition == Alignment.Bottom)
                .Select(panel => _tools[panel.ID])
                .ToList();
            var rightTools = panels
                .Where(panel => panel.DefaultDockPosition == Alignment.Right)
                .Select(panel => _tools[panel.ID])
                .ToList();
            var centerTools = GetDefaultCenterTools(panels);

            var centerDock = CreateToolDock(CenterDockId, Alignment.Unset, centerTools);
            IDock centerArea = centerDock;
            if (bottomTools.Count > 0 || rightTools.Count > 0)
            {
                centerDock.Proportion = 0.7;
                IDock lowerArea;
                if (bottomTools.Count > 0 && rightTools.Count > 0)
                {
                    var bottomDock = CreateToolDock("typed_main_bottom", Alignment.Bottom, bottomTools);
                    var rightDock = CreateToolDock("typed_main_right", Alignment.Right, rightTools);
                    lowerArea = new ProportionalDock
                    {
                        Id = "typed_main_bottom_layout",
                        Orientation = Orientation.Horizontal,
                        VisibleDockables = CreateList<IDockable>(
                            bottomDock,
                            new ProportionalDockSplitter { CanResize = true },
                            rightDock)
                    };
                }
                else if (bottomTools.Count > 0)
                {
                    lowerArea = CreateToolDock("typed_main_bottom", Alignment.Bottom, bottomTools);
                }
                else
                {
                    lowerArea = CreateToolDock("typed_main_right", Alignment.Right, rightTools);
                }
                lowerArea.Proportion = 0.3;

                centerArea = new ProportionalDock
                {
                    Id = "typed_main_center_layout",
                    Orientation = Orientation.Vertical,
                    VisibleDockables = CreateList<IDockable>(
                        centerDock,
                        new ProportionalDockSplitter { CanResize = true },
                        lowerArea)
                };
            }

            IDock mainLayout = centerArea;
            if (leftTools.Count > 0)
            {
                var leftDock = CreateToolDock("typed_main_left", Alignment.Left, leftTools);
                centerArea.Proportion = 0.75;
                mainLayout = new ProportionalDock
                {
                    Id = "typed_main_layout",
                    Orientation = Orientation.Horizontal,
                    VisibleDockables = CreateList<IDockable>(
                        leftDock,
                        new ProportionalDockSplitter { CanResize = true },
                        centerArea)
                };
            }

            return new RootDock
            {
                Id = "typed_main_root",
                Title = "TypeO",
                VisibleDockables = CreateList<IDockable>(mainLayout),
                ActiveDockable = mainLayout
            };
        }

        private bool HasDefaultLayoutPanels(IReadOnlyList<TypeD.View.Panel> panels)
        {
            var panelIds = panels.Select(panel => panel.ID).ToHashSet(StringComparer.Ordinal);
            return new[]
            {
                "typed_componentexplorer",
                "typed_componentbrowser",
                "typed_viewer",
                "typed_content",
                "typed_output",
                "typed_properties",
                "typed_commandhistory",
                "typed_property_editor"
            }.All(panelIds.Contains);
        }

        private IRootDock CreateDefaultLayout(IReadOnlyList<TypeD.View.Panel> panels)
        {
            var panelsByPosition = panels.ToLookup(panel => panel.DefaultDockPosition);
            var leftPanels = panelsByPosition[Alignment.Left].ToList();
            var rightPanels = panelsByPosition[Alignment.Right].ToList();
            var bottomPanels = panelsByPosition[Alignment.Bottom].ToList();

            var explorerTools = leftPanels
                .Where(panel => panel.ID == "typed_componentexplorer")
                .Concat(leftPanels.Where(panel => panel.ID != "typed_componentexplorer" && panel.ID != "typed_componentbrowser"))
                .Select(panel => _tools[panel.ID])
                .ToList();
            var browserTools = leftPanels
                .Where(panel => panel.ID == "typed_componentbrowser")
                .Select(panel => _tools[panel.ID])
                .ToList();
            var propertiesTools = rightPanels
                .Where(panel => panel.ID == "typed_properties" || panel.ID == "typed_commandhistory")
                .Concat(rightPanels.Where(panel => panel.ID != "typed_properties"
                    && panel.ID != "typed_commandhistory" && panel.ID != "typed_property_editor"))
                .Select(panel => _tools[panel.ID])
                .ToList();
            var propertyEditorTools = rightPanels
                .Where(panel => panel.ID == "typed_property_editor")
                .Select(panel => _tools[panel.ID])
                .ToList();
            var centerTools = GetDefaultCenterTools(panels);
            var bottomDock = CreateToolDock("typed_main_bottom", Alignment.Bottom,
                bottomPanels.Select(panel => _tools[panel.ID]).ToList());
            var leftExplorerDock = CreateToolDock("typed_main_left", Alignment.Left, explorerTools);
            var leftBrowserDock = CreateToolDock("typed_main_componentbrowser", Alignment.Left, browserTools);
            var rightPropertiesDock = CreateToolDock("typed_main_right", Alignment.Right, propertiesTools);
            var rightPropertyEditorDock = CreateToolDock("typed_main_property_editor", Alignment.Right, propertyEditorTools);
            var centerDock = CreateToolDock(CenterDockId, Alignment.Unset, centerTools);

            var leftArea = CreateSplitDock(
                "typed_main_left_layout", Orientation.Vertical, leftExplorerDock, leftBrowserDock, 0.66);
            var centerArea = CreateSplitDock(
                "typed_main_center_layout", Orientation.Vertical, centerDock, bottomDock, 0.67);
            var rightArea = CreateSplitDock(
                "typed_main_right_layout", Orientation.Vertical, rightPropertiesDock, rightPropertyEditorDock, 0.66);
            var mainLayout = CreateSplitDock(
                "typed_main_layout", Orientation.Horizontal, leftArea, centerArea, 0.18, rightArea, 0.61);

            return new RootDock
            {
                Id = "typed_main_root",
                Title = "TypeO",
                VisibleDockables = CreateList<IDockable>(mainLayout),
                ActiveDockable = mainLayout
            };
        }

        private ProportionalDock CreateSplitDock(
            string id,
            Orientation orientation,
            IDock first,
            IDock second,
            double firstProportion,
            IDock third = null,
            double secondProportion = 1)
        {
            first.Proportion = firstProportion;
            second.Proportion = third == null ? 1 - firstProportion : secondProportion;
            var dockables = third == null
                ? CreateList<IDockable>(
                    first,
                    new ProportionalDockSplitter { CanResize = true },
                    second)
                : CreateList<IDockable>(
                    first,
                    new ProportionalDockSplitter { CanResize = true },
                    second,
                    new ProportionalDockSplitter { CanResize = true },
                    third);

            if (third != null)
                third.Proportion = 1 - firstProportion - secondProportion;

            return new ProportionalDock
            {
                Id = id,
                Orientation = orientation,
                VisibleDockables = dockables
            };
        }

        private ToolDock CreateToolDock(string id, Alignment alignment, IReadOnlyList<Tool> tools)
        {
            return new ToolDock
            {
                Id = id,
                Alignment = alignment,
                Proportion = alignment == Alignment.Left ? 0.25 : alignment == Alignment.Bottom ? 0.3 : 1,
                VisibleDockables = CreateList<IDockable>(tools.Cast<IDockable>().ToArray()),
                ActiveDockable = tools.FirstOrDefault(),
            };
        }

        private List<Tool> GetDefaultCenterTools(IEnumerable<TypeD.View.Panel> panels)
        {
            return panels
                .Where(panel => panel.DefaultDockPosition == Alignment.Unset)
                .OrderBy(panel => panel.ID == "typed_viewer" ? 0 : panel.ID == "typed_graph" ? 1 : 2)
                .Select(panel => _tools[panel.ID])
                .ToList();
        }

        private Tool CreatePanelTool(TypeD.View.Panel panel)
        {
            var tool = new Tool
            {
                Id = panel.ID,
                Title = panel.Title,
                Content = PanelContentFactory?.Invoke(panel) ?? panel.PanelView,
            };
            _tools[panel.ID] = tool;
            return tool;
        }

        private Tool FindTool(string panelId)
        {
            if (_layout != null)
                return EnumerateDockables(_layout).OfType<Tool>().FirstOrDefault(tool => tool.Id == panelId);

            return _tools.TryGetValue(panelId, out var registeredTool) ? registeredTool : null;
        }

        private IToolDock GetCenterDock()
        {
            if (_layout == null)
                throw new InvalidOperationException("The Dock layout has not been initialized.");

            if (FindDockable(_layout, dockable => dockable.Id == CenterDockId) is IToolDock centerDock)
                return centerDock;

            if (FindDockable(_layout, dockable => dockable is IToolDock) is IToolDock firstToolDock)
                return firstToolDock;

            // If no tool dock found, the layout is broken. Recreate it.
            throw new InvalidOperationException($"The Dock layout does not contain a tool dock for panels. " +
                $"The layout structure may be corrupted. Please reset your dock layout preferences.");
        }

        private IToolDock FindToolDock(Alignment alignment)
        {
            if (alignment == Alignment.Unset)
                return GetCenterDock();

            var dockId = alignment switch
            {
                Alignment.Left => "typed_main_left",
                Alignment.Right => "typed_main_right",
                Alignment.Top => "typed_main_top",
                Alignment.Bottom => "typed_main_bottom",
                _ => null
            };

            if (dockId != null &&
                EnumerateDockables(_layout).OfType<IToolDock>().FirstOrDefault(dock => dock.Id == dockId) is { } namedDock)
            {
                return namedDock;
            }

            return EnumerateDockables(_layout)
                .OfType<IToolDock>()
                .FirstOrDefault(dock => dock.Alignment == alignment);
        }

        private IToolDock CreateToolDockAtDefaultPosition(Alignment alignment)
        {
            if (alignment == Alignment.Unset)
                return GetCenterDock();

            var dockId = alignment switch
            {
                Alignment.Left => "typed_main_left",
                Alignment.Right => "typed_main_right",
                Alignment.Top => "typed_main_top",
                Alignment.Bottom => "typed_main_bottom",
                _ => throw new ArgumentOutOfRangeException(nameof(alignment), alignment, "Unsupported default dock position.")
            };
            var toolDock = CreateToolDock(dockId, alignment, Array.Empty<Tool>());
            var rootDockables = _layout.VisibleDockables;
            if (rootDockables == null || rootDockables.Count == 0)
                throw new InvalidOperationException("The Dock layout does not contain a root layout to attach a panel dock.");

            var existingDockables = rootDockables.ToArray();
            var mainLayout = CreateProportionalDock();
            mainLayout.Id = $"{dockId}_existing_layout";
            mainLayout.Proportion = alignment is Alignment.Left or Alignment.Right ? 0.75 : 0.7;
            mainLayout.VisibleDockables = CreateList<IDockable>(existingDockables);
            foreach (var dockable in existingDockables)
                dockable.Owner = mainLayout;

            var splitter = CreateProportionalDockSplitter();
            var beforeExistingLayout = alignment is Alignment.Left or Alignment.Top;
            var proportionalDock = CreateProportionalDock();
            proportionalDock.Id = $"{dockId}_layout";
            proportionalDock.Orientation = alignment is Alignment.Left or Alignment.Right
                ? Orientation.Horizontal
                : Orientation.Vertical;
            proportionalDock.VisibleDockables = beforeExistingLayout
                ? CreateList<IDockable>(toolDock, splitter, mainLayout)
                : CreateList<IDockable>(mainLayout, splitter, toolDock);
            toolDock.Proportion = alignment is Alignment.Left or Alignment.Right ? 0.25 : 0.3;
            toolDock.Owner = proportionalDock;
            splitter.Owner = proportionalDock;
            mainLayout.Owner = proportionalDock;
            proportionalDock.Owner = _layout;

            rootDockables.Clear();
            rootDockables.Add(proportionalDock);
            _layout.ActiveDockable = proportionalDock;
            return toolDock;
        }

        private IEnumerable<IDockable> EnumerateDockables(IDockable dockable)
        {
            return EnumerateDockables(dockable, new HashSet<IDockable>());
        }

        private IEnumerable<IDockable> EnumerateDockables(IDockable dockable, HashSet<IDockable> visited)
        {
            if (!visited.Add(dockable))
                yield break;

            yield return dockable;
            if (dockable is not IDock dock)
                yield break;

            if (dock.VisibleDockables != null)
            {
                foreach (var child in dock.VisibleDockables)
                {
                    foreach (var descendant in EnumerateDockables(child, visited))
                        yield return descendant;
                }
            }

            if (dock is ISplitViewDock splitViewDock)
            {
                if (splitViewDock.PaneDockable != null &&
                    dock.VisibleDockables?.Contains(splitViewDock.PaneDockable) != true)
                {
                    foreach (var descendant in EnumerateDockables(splitViewDock.PaneDockable, visited))
                        yield return descendant;
                }

                if (splitViewDock.ContentDockable != null &&
                    !ReferenceEquals(splitViewDock.ContentDockable, splitViewDock.PaneDockable) &&
                    dock.VisibleDockables?.Contains(splitViewDock.ContentDockable) != true)
                {
                    foreach (var descendant in EnumerateDockables(splitViewDock.ContentDockable, visited))
                        yield return descendant;
                }
            }

            if (dock is IRootDock rootDock)
            {
                foreach (var hiddenDockable in rootDock.HiddenDockables ?? Array.Empty<IDockable>())
                {
                    foreach (var descendant in EnumerateDockables(hiddenDockable, visited))
                        yield return descendant;
                }

                foreach (var pinnedDockable in rootDock.LeftPinnedDockables ?? Array.Empty<IDockable>())
                {
                    foreach (var descendant in EnumerateDockables(pinnedDockable, visited))
                        yield return descendant;
                }

                foreach (var pinnedDockable in rootDock.RightPinnedDockables ?? Array.Empty<IDockable>())
                {
                    foreach (var descendant in EnumerateDockables(pinnedDockable, visited))
                        yield return descendant;
                }

                foreach (var pinnedDockable in rootDock.TopPinnedDockables ?? Array.Empty<IDockable>())
                {
                    foreach (var descendant in EnumerateDockables(pinnedDockable, visited))
                        yield return descendant;
                }

                foreach (var pinnedDockable in rootDock.BottomPinnedDockables ?? Array.Empty<IDockable>())
                {
                    foreach (var descendant in EnumerateDockables(pinnedDockable, visited))
                        yield return descendant;
                }

                if (rootDock.PinnedDock != null)
                {
                    foreach (var descendant in EnumerateDockables(rootDock.PinnedDock, visited))
                        yield return descendant;
                }

                foreach (var window in rootDock.Windows ?? Array.Empty<IDockWindow>())
                {
                    if (window.Layout == null)
                        continue;

                    foreach (var descendant in EnumerateDockables(window.Layout, visited))
                        yield return descendant;
                }
            }
        }
    }
}
