using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using System;
using TypeD;
using TypeD.Models.Data.SettingContexts;
using TypeD.Models.Interfaces;
using TypeDitor.Models;
using TypeDitor.Models.PropertyTemplates;
using TypeDitor.View;
using TypeDitor.View.Dialogs.Project;
using TypeDitor.Commands;
using TypeDitor.Automation;
using Avalonia.Threading;

namespace TypeDitor
{
    public partial class App : Application
    {
        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            // Models
            var resourceModel = new ResourceModel();
            Resources.Add("ResourceModel", resourceModel);
            TypeDInit.Init(resourceModel);
            resourceModel.Add(new ReleaseNotesModel());
            resourceModel.Get<IPropertyModel>().RegisterTemplate(new FolderListPropertyTemplate());
            var settingModel = resourceModel.Get<ISettingModel>();
            settingModel.InitContext<ProjectScanSettingContext>(null);
            settingModel.InitContext<AutosaveSettingContext>(null);
            ProjectScanSettings.MigrateLegacy(settingModel, resourceModel.Get<ILogModel>());
            ThemeManager.ApplyGlobal();
            CrashHandler.Init(resourceModel);

            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                try
                {
                    var port = Program.ParseAutomationPort(desktop.Args);
                    var projectPath = Program.ParseProjectArgument(desktop.Args);
                    var newProject = Program.ParseNewProjectArguments(desktop.Args);
                    if (port.HasValue)
                    {
                        var automation = new AutomationServer(port.Value, Program.TakeAutomationToken(),
                            (request, cancellation) => AutomationActions.ExecuteAsync(desktop, request, cancellation),
                            message => Dispatcher.UIThread.Post(() => resourceModel.Get<ILogModel>().Log(message)));
                        automation.Start();
                        desktop.Exit += (_, _) => automation.Dispose();
                    }
                    if (newProject != null)
                    {
                        var progress = new ProjectCreationProgressDialog();
                        desktop.MainWindow = progress;
                        progress.Opened += async (_, _) =>
                            await new NewProjectCommand().CreateFromCommandLineAsync(newProject, progress);
                    }
                    else if (projectPath == null)
                    {
                        desktop.MainWindow = new ProjectWindow();
                    }
                    else
                    {
                        var progress = new OpenProjectProgressDialog(projectPath);
                        desktop.MainWindow = progress;
                        progress.Opened += async (_, _) =>
                            await new OpenProjectCommand().OpenAsync(projectPath, progress);
                    }
                }
                catch (Exception exception) when (exception is ArgumentException or NotSupportedException or System.IO.PathTooLongException or System.Net.Sockets.SocketException)
                {
                    var projectWindow = new ProjectWindow();
                    desktop.MainWindow = projectWindow;
                    projectWindow.Opened += async (_, _) =>
                        await MsBox.Avalonia.MessageBoxManager.GetMessageBoxStandard(
                            "Invalid command line", exception.Message,
                            MsBox.Avalonia.Enums.ButtonEnum.Ok,
                            MsBox.Avalonia.Enums.Icon.Error).ShowWindowDialogAsync(projectWindow);
                }
            }

            base.OnFrameworkInitializationCompleted();
        }
    }
}