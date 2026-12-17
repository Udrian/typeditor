using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using TypeD.Models.Data;
using TypeD.Models.Data.SettingContexts;
using TypeD.Models.Interfaces;
using TypeD.View;

namespace TypeDitor.View.Toolbars
{
    internal sealed class ToolbarLayout
    {
        internal sealed class State
        {
            public string Order { get; set; } = string.Empty;
            public Dictionary<string, int> Rows { get; set; } = new();
            public string[] HiddenGroups { get; set; } = Array.Empty<string>();
        }

        private readonly ToolbarPanel _panel;
        private readonly ISettingModel _settings;
        private string[] _defaultOrder;
        private HashSet<string> _hiddenGroups = new(StringComparer.Ordinal);

        public ToolbarLayout(ToolbarPanel panel, ISettingModel settings)
        {
            _panel = panel;
            _settings = settings;
        }

        public void Initialize()
        {
            _defaultOrder = _panel.Children.Select(child => (string)child.Tag).ToArray();
            Apply(Capture(), persist: false);
            _panel.LayoutChanged = SavePosition;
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
                    ?? throw new JsonException("The hidden toolbar groups setting must be an array.")
            };
            Validate(state);
            return state;
        }

        public void Apply(State state, bool persist = true)
        {
            Validate(state);
            var order = state.Order.Split(';', StringSplitOptions.RemoveEmptyEntries);
            var defaultOrder = _defaultOrder ?? throw new InvalidOperationException("The toolbar has not been initialized.");
            var children = _panel.Children
                .OrderBy(child => Array.IndexOf(order, (string)child.Tag) is var index && index >= 0 ? index : int.MaxValue)
                .ThenBy(child => Array.IndexOf(defaultOrder, (string)child.Tag))
                .ToArray();
            for (var i = 0; i < children.Length; i++)
            {
                var index = _panel.Children.IndexOf(children[i]);
                if (index != i)
                    _panel.Children.Move(index, i);
            }
            _panel.SetRows(state.Rows);
            _hiddenGroups = new HashSet<string>(state.HiddenGroups, StringComparer.Ordinal);
            foreach (var group in _panel.Children)
                group.IsVisible = !_hiddenGroups.Contains((string)group.Tag);

            if (!persist)
                return;
            var context = _settings.GetContext<MainWindowSettingContext>(SettingLevel.User);
            context.ToolbarGroupOrder.Value = state.Order;
            context.ToolbarGroupRows.Value = JsonSerializer.Serialize(state.Rows);
            context.HiddenToolbarGroups.Value = JsonSerializer.Serialize(state.HiddenGroups);
            _settings.SetContext(context);
        }

        public static void Validate(State state)
        {
            if (state == null || state.Order == null || state.Rows == null || state.HiddenGroups == null
                || state.HiddenGroups.Any(name => name == null))
                throw new JsonException("The saved toolbar layout is invalid.");
        }

        public void ToggleVisibility(Control group)
        {
            var name = (string)group.Tag;
            group.IsVisible = !group.IsVisible;
            if (group.IsVisible)
                _hiddenGroups.Remove(name);
            else
                _hiddenGroups.Add(name);

            var context = _settings.GetContext<MainWindowSettingContext>(SettingLevel.User);
            context.HiddenToolbarGroups.Value = JsonSerializer.Serialize(_hiddenGroups);
            _settings.SetContext(context);
        }

        private void SavePosition(IReadOnlyList<string> order, IReadOnlyDictionary<string, int> rows)
        {
            var context = _settings.GetContext<MainWindowSettingContext>(SettingLevel.User);
            context.ToolbarGroupOrder.Value = string.Join(';', order);
            context.ToolbarGroupRows.Value = JsonSerializer.Serialize(rows);
            _settings.SetContext(context);
        }
    }
}
