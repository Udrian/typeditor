using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Text;
using TypeD.Models.Data;
using TypeD.Models.Interfaces;
using TypeD.Models.Providers.Interfaces;
using TypeD.ViewModel;
using TypeDitor.Models;
using TypeDitor.View.Dialogs.Project;

namespace TypeDitor.Commands
{
    internal class NewProjectCommand : ProjectCommands
    {
        // Providers
        private IRecentProvider RecentProvider { get; set; }
        private IProjectProvider ProjectProvider { get; set; }
        private ILogModel LogModel { get; set; }

        public NewProjectCommand() : base()
        {
            RecentProvider = ResourceModel.Get<IRecentProvider>();
            ProjectProvider = ResourceModel.Get<IProjectProvider>();
            LogModel = ResourceModel.Get<ILogModel>();
        }

        internal async Task CreateFromCommandLineAsync(Program.NewProjectArguments arguments, ProjectCreationProgressDialog progress)
        {
            var step = "validating the destination";
            try
            {
                await progress.ShowAndWaitForFirstFrameAsync();
                ValidateDestination(arguments.Directory);
                step = "selecting modules";
                progress.Report(new ProgressUpdate(0, "Selecting modules"));
                var requested = arguments.Modules;
                var available = requested.Count == 0 || requested.Any(module => string.IsNullOrEmpty(module.Version))
                    ? (await ResourceModel.Get<IModuleProvider>().List(null)).ToList()
                    : null;
                var modules = ResolveModules(requested, available);
                var name = Path.GetFileName(arguments.Directory);
                step = "creating the project";
                var project = await ProjectProvider.Create(name, arguments.Directory, $"{name}.sln", name,
                    modules, null, update =>
                    {
                        step = string.IsNullOrEmpty(update.SubTask) ? update.Message : $"{update.Message}: {update.SubTask}";
                        progress.Report(update);
                    });
                if (project == null)
                    throw new InvalidOperationException("The project provider returned no project.");
                foreach (var module in modules)
                {
                    var installed = project.Modules.FirstOrDefault(item =>
                        string.Equals(item.Name, module.Name, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(item.Author, module.Author, StringComparison.OrdinalIgnoreCase));
                    if (installed == null || (!string.Equals(installed.Version, module.Version, StringComparison.OrdinalIgnoreCase)
                        && ModuleSelection.CompareVersions(installed.Version, module.Version) <= 0))
                        throw new InvalidOperationException($"Module {module.Author}@{module.Name}-{module.Version} was not installed.");
                }
                step = "verifying the project build";
                if (!await ResourceModel.Get<IProjectModel>().Build(project))
                    throw new InvalidOperationException("The created project did not build successfully. See the build log for details.");
                step = "adding the project to recent projects";
                RecentProvider.Add(project.ProjectFilePath, project.ProjectName);
                try
                {
                    ProjectScanSettings.AddFolder(ResourceModel.Get<ISettingModel>(), Path.GetDirectoryName(arguments.Directory));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                    ArgumentException or InvalidOperationException or NotSupportedException)
                {
                    LogModel.Log($"Could not add the project scan folder: {exception}");
                }
                step = "opening the project";
                OpenMainWindow(project);
            }
            catch (Exception exception)
            {
                LogModel.Log($"Could not create project '{arguments.Directory}' during {step}: {exception}");
                if (ReferenceEquals(ViewModelBase.MainWindow, progress))
                {
                    var projectWindow = new TypeDitor.View.ProjectWindow();
                    ViewModelBase.MainWindow = projectWindow;
                    projectWindow.Show();
                }
                var output = progress.GetCmdOutput();
                progress.Close();
                ThemeManager.ApplyGlobal();
                var dialog = new ErrorDetailsDialog("Could not create the project",
                    $"Project creation failed while {step}.{Environment.NewLine}{Environment.NewLine}{exception.Message}",
                    "The destination may contain partially created files. Check the details before retrying.",
                    $"{exception}{Environment.NewLine}{Environment.NewLine}Command output:{Environment.NewLine}{output}");
                await dialog.ShowDialog(ViewModelBase.MainWindow);
            }
        }

        internal static void ValidateDestination(string directory)
        {
            if (File.Exists(directory) || (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any()))
                throw new IOException($"The project directory '{directory}' is not empty.");
        }

        internal static ObservableCollection<(string Author, string Name, string Version, string LocalPath)> ResolveModules(
            IReadOnlyList<ModuleDependency> requested, IReadOnlyList<ModuleList> available)
        {
            if (requested.Count == 0)
            {
                var core = available?.FirstOrDefault(module => module.Name == "TypeOCore")
                    ?? throw new InvalidOperationException("TypeOCore is not available in the module registry.");
                requested = new[] { new ModuleDependency { Author = core.Author, Name = core.Name } };
            }
            var result = new ObservableCollection<(string Author, string Name, string Version, string LocalPath)>();
            foreach (var module in requested)
            {
                var version = module.Version;
                if (string.IsNullOrEmpty(version))
                {
                    var entry = available?.FirstOrDefault(item =>
                        string.Equals(item.Author, module.Author, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(item.Name, module.Name, StringComparison.OrdinalIgnoreCase));
                    version = entry == null ? null : ModuleSelection.LatestVersion(entry.Versions.Select(item => item.Version));
                    if (string.IsNullOrEmpty(version))
                        throw new InvalidOperationException($"No release version is available for {module.Author}@{module.Name}.");
                }
                result.Add((module.Author, module.Name, version, null));
            }
            return result;
        }

        public async override void Execute(object param)
        {
            var newProjectDialog = new NewProjectDialog();
            ProjectCreationProgressDialog progressDialog = null;
            if (await newProjectDialog.ShowDialog<bool>(ViewModelBase.MainWindow) == true)
            {
                var logLines = new ConcurrentQueue<string>();
                var currentStep = "Starting";
                const string LogName = "NewProjectErrorLog";
                try
                {
                    LogModel.AttachLogOutput(LogName, line => logLines.Enqueue($"[{DateTime.Now:HH:mm:ss}] {line}"));

                    var name = Path.GetFileNameWithoutExtension(newProjectDialog.ViewModel.ProjectName);
                    var location = this.IsDirectory(newProjectDialog.ViewModel.ProjectLocation) ? newProjectDialog.ViewModel.ProjectLocation : Path.GetDirectoryName(newProjectDialog.ViewModel.ProjectLocation);
                    var solution = $"{newProjectDialog.ViewModel.ProjectCSSolutionName}.sln";
                    var project = Path.GetFileNameWithoutExtension(newProjectDialog.ViewModel.ProjectCSProjectName);

                    // Collect selected modules with author information
                    currentStep = "Collecting selected modules";
                    var selectedModules = newProjectDialog.ViewModel.GetSelectedModules();
                    var modulesToAdd = new ObservableCollection<(string Author, string Name, string Version, string LocalPath)>(
                        selectedModules.Select(m => (m.Author, m.Name, m.Version, m.LocalPath))
                    );
                    logLines.Enqueue($"[{DateTime.Now:HH:mm:ss}] > Selected {modulesToAdd.Count} modules");

                    //New project
                    currentStep = "Creating project";
                    progressDialog = new ProjectCreationProgressDialog();
                    await progressDialog.ShowAndWaitForFirstFrameAsync();
                    
                    var newProject = await ProjectProvider.Create(name,
                                                                location,
                                                                solution,
                                                                project,
                                                                modulesToAdd,
                                                                (progress) =>
                                                                {
                                                                    if (progress >= 100)
                                                                    {
                                                                        progressDialog.Close();
                                                                    }
                                                                },
                                                                (update) =>
                                                                {
                                                                    currentStep = string.IsNullOrEmpty(update.SubTask) ? update.Message : $"{update.Message} ({update.SubTask})";
                                                                    progressDialog.Report(update);
                                                                });
                    
                    currentStep = "Adding to recent projects";
                    RecentProvider.Add(newProject.ProjectFilePath, newProject.ProjectName);
                    currentStep = "Adding project folder to scan folders";
                    try
                    {
                        ProjectScanSettings.AddFolder(ResourceModel.Get<ISettingModel>(), location);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                        ArgumentException or InvalidOperationException or NotSupportedException)
                    {
                        LogModel.Log($"Could not add '{location}' to the project scan folders: {exception}");
                    }
                    currentStep = "Opening project";
                    this.OpenMainWindow(newProject);
                }
                catch (Exception e)
                {
                    progressDialog?.Close();
                    var projectPath = Path.Combine(
                        this.IsDirectory(newProjectDialog.ViewModel.ProjectLocation) ? newProjectDialog.ViewModel.ProjectLocation : Path.GetDirectoryName(newProjectDialog.ViewModel.ProjectLocation),
                        Path.GetFileNameWithoutExtension(newProjectDialog.ViewModel.ProjectName)
                    );
                    var details = new StringBuilder();
                    details.AppendLine($"Project: {projectPath}");
                    details.AppendLine($"Failed during: {currentStep}");
                    details.AppendLine();
                    details.AppendLine("Log:");
                    foreach (var line in logLines) details.AppendLine(line);
                    details.AppendLine();
                    details.AppendLine("CMD Output:");
                    if (progressDialog != null)
                    {
                        var cmdOutput = progressDialog.GetCmdOutput();
                        if (!string.IsNullOrEmpty(cmdOutput))
                        {
                            details.AppendLine(cmdOutput);
                        }
                        else
                        {
                            details.AppendLine("(No command output captured)");
                        }
                    }
                    details.AppendLine();
                    details.AppendLine("Exception:");
                    details.AppendLine(e.ToString());

                    ShowErrorDetails(
                        "Could not create the project",
                        $"Project creation failed while: {currentStep}.{Environment.NewLine}{Environment.NewLine}{e.Message}",
                        "Check that the project location is valid and accessible. If modules were selected, verify they are available. Show the details for the log of what happened before the error.",
                        details.ToString());
                }
                finally
                {
                    LogModel.DetachLogOutput(LogName);
                }
            }
        }
    }
}
