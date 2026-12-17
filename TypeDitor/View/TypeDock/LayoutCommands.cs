using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using TypeD.Models.Interfaces;
using TypeDitor.View.Toolbars;

namespace TypeDitor.View.TypeDock
{
    internal static class LayoutCommands
    {
        public static IEnumerable<IDisposable> Register(IEditorCommandRegistry registry, DockLayoutPresets presets, Window owner)
        {
            yield return registry.Register(
                "layout.save", "Save layout",
                "Save the current arrangement to the selected layout.",
                "global", string.Empty,
                async _ => await LayoutingToolbar.Run(owner, presets.Save),
                _ => presets.CanModify);
            yield return registry.Register(
                "layout.load", "Load layout",
                "Choose and restore a saved layout.",
                "global", string.Empty,
                async _ =>
                {
                    var name = await new LayoutSelector(presets).ShowDialog<string>(owner);
                    if (name != null)
                        await LayoutingToolbar.Run(owner, () => presets.Select(name));
                });
        }

        private sealed class LayoutSelector : Window
        {
            public LayoutSelector(DockLayoutPresets presets)
            {
                Title = "Load layout";
                Width = 360;
                Height = 300;
                CanResize = true;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
                var list = new ListBox
                {
                    Name = "Layouts",
                    ItemsSource = presets.Names,
                    SelectedItem = presets.Selected
                };
                var load = new Button { Name = "Load", Content = "Load", IsDefault = true };
                var cancel = new Button { Name = "Cancel", Content = "Cancel", IsCancel = true };
                void Select()
                {
                    if (list.SelectedItem is string name)
                        Close(name);
                }
                load.Click += (_, _) => Select();
                list.DoubleTapped += (_, _) => Select();
                list.AddHandler(KeyDownEvent, (_, e) =>
                {
                    if (e.Key == Key.Enter)
                    {
                        e.Handled = true;
                        Select();
                    }
                }, RoutingStrategies.Tunnel);
                cancel.Click += (_, _) => Close(null);
                var buttons = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { cancel, load }
                };
                var grid = new Grid { Margin = new Thickness(16), RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 8 };
                grid.Children.Add(new TextBlock { Text = "Choose a layout:" });
                Grid.SetRow(list, 1);
                grid.Children.Add(list);
                Grid.SetRow(buttons, 2);
                grid.Children.Add(buttons);
                Content = grid;
                Opened += (_, _) => list.Focus();
            }
        }
    }
}
