using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
using MsBox.Avalonia;
using MsBox.Avalonia.Enums;
using TypeD.Models.Interfaces;
using TypeD.ViewModel;
using TypeDitor.Models;
using TypeDitor.Models.Interfaces;
using TypeOProject = TypeD.Models.Data.Project;

namespace TypeDitor.View.Dialogs.Tools
{
    public sealed class AboutModuleDisplay
    {
        public string Name { get; init; }
        public string Version { get; init; }
        public string GitPage { get; init; }
        public string BuildDescription { get; init; }
        public object NotesSource { get; init; }
        public bool HasGitPage => !string.IsNullOrEmpty(GitPage);
        public bool HasBuildDescription => !string.IsNullOrEmpty(BuildDescription);
    }

    public partial class AboutDialog : Window
    {
        private readonly IResourceModel _resources;
        private readonly IReleaseNotesModel _releaseNotes;

        public AboutDialog() : this(null) { }

        public AboutDialog(TypeOProject project) : this(project, ViewModelBase.ResourceModel) { }

        internal AboutDialog(TypeOProject project, IResourceModel resources)
        {
            InitializeComponent();

            _resources = resources;
            _releaseNotes = resources.Get<IReleaseNotesModel>();
            var editorAssembly = typeof(MainWindow).Assembly;
            var typeDAssembly = typeof(TypeOProject).Assembly;
            TypeDitorVersion.Text = $"Version {_releaseNotes.AssemblyVersion(editorAssembly)}";
            TypeDitorBuild.Text = $"Built {GetBuildTime(editorAssembly)}";
            TypeDVersion.Text = $"Version {_releaseNotes.AssemblyVersion(typeDAssembly)}";
            TypeDBuild.Text = $"Built {GetBuildTime(typeDAssembly)}";
            ProjectName.Text = project == null ? "No project is open" : $"Project: {project.ProjectName}";
            RuntimeInfo.Text = $"{RuntimeInformation.FrameworkDescription} · {Environment.OSVersion.VersionString}";

            var modules = project?.Modules;
            NoModulesText.IsVisible = modules == null || modules.Count == 0;
            if (modules == null) return;

            ModulesList.ItemsSource = modules.ConvertAll(module =>
            {
                var assembly = module.ModuleTypeInfo?.Assembly;
                var local = module.IsLocal;
                var version = local ? module.TypeO?.Version ?? "Local" : module.Version;
                var gitPage = string.IsNullOrWhiteSpace(module.Author) || string.IsNullOrWhiteSpace(module.Name)
                    ? null
                    : $"https://github.com/{Uri.EscapeDataString(module.Author)}/{Uri.EscapeDataString(module.Name)}";
                return new AboutModuleDisplay
                {
                    Name = module.Name,
                    Version = $"Version {version}",
                    GitPage = gitPage,
                    NotesSource = _releaseNotes.ModuleSource(module),
                    BuildDescription = local
                        ? $"Local build · Built {GetBuildTime(assembly)}"
                        : null
                };
            });
        }

        private async void EditorReleaseNotes_Click(object sender, RoutedEventArgs e)
        {
            var source = _releaseNotes.Sources(null)[0];
            await new ReleaseNotesDialog(new[] { _releaseNotes.History(source) }, _resources).ShowDialog(this);
        }

        private async void EngineReleaseNotes_Click(object sender, RoutedEventArgs e)
        {
            await new ReleaseNotesDialog(new[] { _releaseNotes.History(_releaseNotes.EngineSource()) }, _resources).ShowDialog(this);
        }

        private async void ModuleReleaseNotes_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: ReleaseNotesSource source })
                await new ReleaseNotesDialog(new[] { _releaseNotes.History(source) }, _resources).ShowDialog(this);
        }

        private static string GetBuildTime(Assembly assembly)
        {
            var location = assembly?.Location;
            return !string.IsNullOrEmpty(location) && File.Exists(location)
                ? File.GetLastWriteTime(location).ToString("g", CultureInfo.CurrentCulture)
                : "unavailable";
        }

        private async void OpenLink_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: string url }
                || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps)
                return;

            try
            {
                Process.Start(new ProcessStartInfo { FileName = uri.AbsoluteUri, UseShellExecute = true });
            }
            catch (Win32Exception exception)
            {
                await ShowLinkError(exception);
            }
            catch (InvalidOperationException exception)
            {
                await ShowLinkError(exception);
            }
        }

        private async Task ShowLinkError(Exception exception)
        {
            var dialog = MessageBoxManager.GetMessageBoxStandard(
                "Could not open link",
                exception.Message,
                ButtonEnum.Ok,
                MsBox.Avalonia.Enums.Icon.Error);
            await dialog.ShowWindowDialogAsync(this);
        }

        private void OnClose(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
