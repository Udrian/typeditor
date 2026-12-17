using System;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MsBox.Avalonia;
using MsBox.Avalonia.Enums;
using TypeDitor.View.TypeDock;

namespace TypeDitor.View.Toolbars
{
    internal sealed class LayoutingToolbar : StackPanel
    {
        private readonly DockLayoutPresets _presets;
        private readonly Window _owner;
        private readonly ComboBox _layouts;
        private readonly Button _save;
        private readonly Button _delete;
        private bool _refreshing;

        public LayoutingToolbar(DockLayoutPresets presets, Window owner)
        {
            _presets = presets;
            _owner = owner;
            Orientation = Orientation.Horizontal;
            Spacing = 4;
            VerticalAlignment = VerticalAlignment.Center;

            _layouts = new ComboBox { Width = 130, MinHeight = 0, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(_layouts, "Select a saved layout");
            _layouts.SelectionChanged += async (_, _) =>
            {
                if (_refreshing || _layouts.SelectedItem is not string name || name == _presets.Selected)
                    return;
                await Run(_owner, () => _presets.Select(name));
                Refresh();
            };
            Children.Add(_layouts);
            Children.Add(AddButton("New", "Create a layout from the current arrangement", async () =>
            {
                var dialog = new LayoutNameDialog(_presets);
                await dialog.ShowDialog(_owner);
            }));
            _save = AddButton("Save", "Save the current arrangement to the selected layout",
                async () => await Run(_owner, _presets.Save));
            Children.Add(_save);
            Children.Add(AddButton("Reset", "Restore the selected layout",
                async () => await Run(_owner, _presets.Reset)));
            _delete = AddButton("Delete", "Delete the selected layout", async () =>
            {
                var confirmation = MessageBoxManager.GetMessageBoxStandard("Delete layout",
                    $"Delete the '{_presets.Selected}' layout?", ButtonEnum.YesNo, Icon.Question);
                if (await confirmation.ShowWindowDialogAsync(_owner) == ButtonResult.Yes)
                    await Run(_owner, _presets.Delete);
            });
            Children.Add(_delete);
            _presets.Changed += Refresh;
            Refresh();
        }

        private static Button AddButton(string text, string tip, Func<System.Threading.Tasks.Task> action)
        {
            var button = new Button { Content = text, Padding = new Thickness(5), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(button, tip);
            button.Click += async (_, _) => await action();
            return button;
        }

        internal static async System.Threading.Tasks.Task Run(Window owner, Action action)
        {
            try
            {
                action();
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentException)
            {
                var message = MessageBoxManager.GetMessageBoxStandard("Layout error", exception.Message, ButtonEnum.Ok, Icon.Error);
                await message.ShowWindowDialogAsync(owner);
            }
        }

        private void Refresh()
        {
            _refreshing = true;
            try
            {
                _layouts.ItemsSource = _presets.Names;
                _layouts.SelectedItem = _presets.Selected;
                _save.IsEnabled = _presets.CanModify;
                _delete.IsEnabled = _presets.CanModify;
            }
            finally
            {
                _refreshing = false;
            }
        }

        private sealed class LayoutNameDialog : Window
        {
            public LayoutNameDialog(DockLayoutPresets presets)
            {
                Title = "New layout";
                Width = 360;
                SizeToContent = SizeToContent.Height;
                CanResize = false;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
                var name = new TextBox { PlaceholderText = "Layout name", MinWidth = 240 };
                var error = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, IsVisible = false };
                var create = new Button { Content = "Create", IsDefault = true };
                var cancel = new Button { Content = "Cancel", IsCancel = true };
                create.Click += (_, _) =>
                {
                    try
                    {
                        presets.Create(name.Text);
                        Close();
                    }
                    catch (ArgumentException exception)
                    {
                        error.Text = exception.Message;
                        error.IsVisible = true;
                    }
                };
                cancel.Click += (_, _) => Close();
                Content = new StackPanel
                {
                    Margin = new Thickness(16),
                    Spacing = 8,
                    Children =
                    {
                        new TextBlock { Text = "Name the new layout:" },
                        name,
                        error,
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
                            HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, create } }
                    }
                };
                Opened += (_, _) => name.Focus();
            }
        }
    }
}
