using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using MsBox.Avalonia;
using MsBox.Avalonia.Enums;
using TypeD.Models.Interfaces;
using TypeDitor.Models;
using TypeDitor.Models.Interfaces;

namespace TypeDitor.View.Dialogs.Tools
{
    public partial class ReleaseNotesDialog : Window
    {
        private readonly IReadOnlyList<ReleaseNotesSection> _sections;
        private readonly IReleaseNotesModel _releaseNotes;
        private readonly string _projectPath;

        public ReleaseNotesDialog()
        {
            InitializeComponent();
        }

        internal ReleaseNotesDialog(IReadOnlyList<ReleaseNotesSection> sections, IResourceModel resources, string projectPath = null)
            : this()
        {
            _sections = sections;
            _releaseNotes = resources.Get<IReleaseNotesModel>();
            _projectPath = projectPath;
            Heading.Text = projectPath == null ? "Release history" : "What's new";
            HideButton.IsVisible = projectPath != null;
            HideButton.IsEnabled = sections.Any(section => !section.Source.IsLocal);
            UnavailableNotice.IsVisible = projectPath != null && sections.Any(section => !section.Available);
            Sections.ItemsSource = sections;
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private async void Hide_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                _releaseNotes.Acknowledge(_projectPath, _sections);
                Close();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                await MessageBoxManager.GetMessageBoxStandard("Could not save release notes",
                    $"The acknowledgement could not be saved.{Environment.NewLine}{exception.Message}",
                    ButtonEnum.Ok, MsBox.Avalonia.Enums.Icon.Error).ShowWindowDialogAsync(this);
            }
        }
    }
}
