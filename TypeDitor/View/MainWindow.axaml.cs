using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using MsBox.Avalonia;
using MsBox.Avalonia.Enums;
using TypeD.Models.Data;
using TypeD.ViewModel;
using TypeDitor.Models.Interfaces;
using TypeDitor.ViewModel;
using TypeDitor.View.Dialogs.Tools;

namespace TypeDitor.View
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        // Properties
        private bool CanClose { get; set; } = false;
        private ProjectWindow ProjectWindow { get; set; }

        // ViewModel
        MainWindowViewModel ViewModel { get; set; }

        // Constructors
        public MainWindow(Project loadedProject)
        {
            InitializeComponent();

            ViewModel = new MainWindowViewModel(this, loadedProject);
            
            DataContext = ViewModel;

            ViewModel.InitUI(this);
            Opened += ShowReleaseNotes;
            AddHandler(KeyDownEvent, MainWindow_KeyDown, RoutingStrategies.Tunnel);
            WarningIssuesPopup.DataContext = ViewModel;
            ErrorIssuesPopup.DataContext = ViewModel;
        }

        public Menu TopMenu { get { return _TopMenu; } }
        public TypeD.View.ToolbarPanel ToolbarPanel { get { return Toolbar; } }

        private async void ShowReleaseNotes(object sender, EventArgs e)
        {
            if (ViewModel.LoadedProject.IsPartiallyLoaded)
                return;
            try
            {
                var resources = ViewModelBase.ResourceModel;
                var notes = resources.Get<IReleaseNotesModel>();
                var projectPath = ViewModel.LoadedProject.ProjectFilePath;
                var sections = notes.Pending(notes.Sources(ViewModel.LoadedProject), notes.ReadAcknowledged(projectPath));
                if (sections.Count > 0)
                    await new ReleaseNotesDialog(sections, resources, projectPath).ShowDialog(this);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                Trace.TraceError($"Could not check release notes: {exception}");
                await MessageBoxManager.GetMessageBoxStandard("Release notes unavailable",
                    $"Release notes could not be checked. The project is still open.{Environment.NewLine}{exception.Message}",
                    ButtonEnum.Ok, MsBox.Avalonia.Enums.Icon.Warning).ShowWindowDialogAsync(this);
            }
        }

        private void ViewMenu_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            if (ReferenceEquals(sender, e.Source))
            {
                ViewModel.RefreshPanelMenu(PanelsMenu);
                ViewModel.RefreshToolbarMenu(ToolbarMenu);
            }
        }

        private void MainWindow_KeyDown(object sender, KeyEventArgs e)
        {
            // Let focused text boxes keep the standard text editing shortcuts (select all, copy, paste, ...).
            var textBoxFocused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox;
            if (textBoxFocused
                && e.KeyModifiers == KeyModifiers.Control
                && e.Key is Key.A or Key.C or Key.D or Key.V or Key.X or Key.Z or Key.Y)
                return;
            // Navigation and editing keys without Ctrl/Alt/Meta (Home, End, Delete, ...) belong to the text box.
            if (textBoxFocused
                && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == 0
                && e.Key is Key.Home or Key.End or Key.Delete or Key.Back or Key.Left or Key.Right or Key.Up or Key.Down or Key.PageUp or Key.PageDown)
                return;
            var shortcut = TypeD.Models.Data.EditorShortcut.FromKey(
                e.Key.ToString(),
                e.KeyModifiers.HasFlag(KeyModifiers.Control),
                e.KeyModifiers.HasFlag(KeyModifiers.Shift),
                e.KeyModifiers.HasFlag(KeyModifiers.Alt),
                e.KeyModifiers.HasFlag(KeyModifiers.Meta));

            if (ViewModel.TryExecuteShortcut(shortcut, "global"))
                e.Handled = true;
        }

        private void ModulesMenuItem_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.OpenModulesWindow();
        }

        private void OpenProjectWindow_Click(object sender, RoutedEventArgs e)
        {
            OpenProjectWindow();
        }

        public void OpenProjectWindow()
        {
            if (ProjectWindow != null)
            {
                ProjectWindow.Activate();
                return;
            }

            ProjectWindow = new ProjectWindow();
            ProjectWindow.Closed += (_, _) => ProjectWindow = null;
            ProjectWindow.Show(this);
        }

        private async void AboutMenuItem_Click(object sender, RoutedEventArgs e)
        {
            await new AboutDialog(ViewModel.LoadedProject).ShowDialog(this);
        }

        private async void Window_Closing(object sender, WindowClosingEventArgs e)
        {
            if (CanClose) return;

            e.Cancel = true;
            var result = await ViewModel.OnClose();
            if(!result)
            {
                CanClose = true;
                this.Close();
            }
        }

        private void OptionsMenuItem_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.OpenOptionsWindow();
        }

        private void ThemeMenuItem_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.OpenThemeWindow();
        }

        private void CommandPaletteMenuItem_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.ExecuteCommand("command-palette.open");
        }

        private void WarningBadge_Click(object sender, RoutedEventArgs e)
        {
            ErrorIssuesPopup.IsOpen = false;
            WarningIssuesPopup.IsOpen = !WarningIssuesPopup.IsOpen;
        }

        private void ErrorBadge_Click(object sender, RoutedEventArgs e)
        {
            WarningIssuesPopup.IsOpen = false;
            ErrorIssuesPopup.IsOpen = !ErrorIssuesPopup.IsOpen;
        }

        private async void OpenBuildIssueInExternalEditor_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Control { DataContext: BuildIssueDisplay issue })
                return;

            try
            {
                await ViewModel.OpenBuildIssueInExternalEditor(issue);
            }
            catch (Exception exception)
            {
                var box = MsBox.Avalonia.MessageBoxManager.GetMessageBoxStandard(
                    "External editor error",
                    $"Could not open the issue location:{Environment.NewLine}{exception.Message}",
                    MsBox.Avalonia.Enums.ButtonEnum.Ok,
                    MsBox.Avalonia.Enums.Icon.Error);
                await box.ShowWindowDialogAsync(this);
            }
        }
    }
}
