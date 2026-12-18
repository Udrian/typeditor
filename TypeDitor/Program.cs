using Avalonia;
using Avalonia.OpenGL;
using System;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Collections.Generic;
using TypeD.Models.Data;

namespace TypeDitor
{
    class Program
    {
        internal sealed record NewProjectArguments(string Directory, IReadOnlyList<ModuleDependency> Modules);

        internal static string AutomationToken { get; private set; }

        internal static string TakeAutomationToken()
        {
            var token = AutomationToken;
            AutomationToken = null;
            return token;
        }

        // Initialization code. Don't use any Avalonia, third-party APIs or any
        // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
        // yet and stuff might break.
        [STAThread]
        public static void Main(string[] args)
        {
            if (Array.IndexOf(args, "--automation-port") >= 0)
            {
                AutomationToken = Environment.GetEnvironmentVariable("TYPEDITOR_AUTOMATION_TOKEN");
                Environment.SetEnvironmentVariable("TYPEDITOR_AUTOMATION_TOKEN", null);
            }
            LaunchTypeDater();
            BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }

        internal static string ParseProjectArgument(string[] args)
        {
            if (args == null || args.Length == 0) return null;
            var index = Array.IndexOf(args, "--project");
            if (index < 0) return null;
            if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1])
                || args[index + 1].StartsWith("--", StringComparison.Ordinal)
                || Array.IndexOf(args, "--project", index + 1) >= 0)
                throw new ArgumentException("Usage: TypeDitor.exe --project <project.typeo>");

            var path = Path.GetFullPath(args[index + 1]);
            if (!path.EndsWith(".typeo", StringComparison.Ordinal))
                throw new ArgumentException("The project path must point to a .typeo project file.");
            return path;
        }

        internal static int? ParseAutomationPort(string[] args)
        {
            if (args == null) return null;
            var index = Array.IndexOf(args, "--automation-port");
            if (index < 0) return null;
            if (index + 1 >= args.Length
                || Array.IndexOf(args, "--automation-port", index + 1) >= 0
                || !int.TryParse(args[index + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                || port < 1 || port > 65535)
                throw new ArgumentException("Usage: --automation-port <port from 1 to 65535>");
            return port;
        }

        internal static NewProjectArguments ParseNewProjectArguments(string[] args)
        {
            if (args == null) return null;
            var index = Array.IndexOf(args, "--new-project");
            var moduleIndex = Array.IndexOf(args, "--module");
            if (index < 0)
            {
                if (moduleIndex >= 0) throw new ArgumentException("--module requires --new-project.");
                return null;
            }
            if (Array.IndexOf(args, "--project") >= 0)
                throw new ArgumentException("--new-project and --project cannot be combined.");
            if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1])
                || args[index + 1].StartsWith("--", StringComparison.Ordinal)
                || Array.IndexOf(args, "--new-project", index + 1) >= 0)
                throw new ArgumentException("Usage: --new-project <directory> [--module <author@name[-version]>]...");

            var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[index + 1]));
            var name = Path.GetFileName(directory);
            if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || name.Contains(' ') || name.Contains('.')
                || !(char.IsLetter(name[0]) || name[0] == '_'))
                throw new ArgumentException("The project directory must have a valid project name.");

            var modules = new List<ModuleDependency>();
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] != "--module") continue;
                if (++i >= args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith("--", StringComparison.Ordinal)
                    || args[i].Contains(';') || args[i].Any(char.IsWhiteSpace) || args[i].Count(c => c == '@') != 1)
                    throw new ArgumentException("Each --module requires author@name or author@name-version.");
                var module = ModuleDependency.Parse(args[i]);
                if (string.IsNullOrWhiteSpace(module.Author) || string.IsNullOrWhiteSpace(module.Name)
                    || (args[i].Contains('-') && string.IsNullOrWhiteSpace(module.Version))
                    || modules.Exists(existing => string.Equals(existing.Name, module.Name, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException($"Invalid or duplicate module '{args[i]}'.");
                modules.Add(module);
            }
            return new NewProjectArguments(directory, modules);
        }

        // Silently runs TypeDater in update mode when it is installed next to TypeDitor.
        // TypeDater exits on its own when there is no newer version, and closes us by pid when an update is accepted.
        private static void LaunchTypeDater()
        {
            try
            {
                var exeDirectory = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
                var typeDaterPath = Path.Combine(exeDirectory, OperatingSystem.IsWindows() ? "TypeDater.exe" : "TypeDater");
                if (!File.Exists(typeDaterPath)) return;

                var startInfo = new ProcessStartInfo
                {
                    FileName = typeDaterPath,
                    WorkingDirectory = exeDirectory,
                    UseShellExecute = true
                };
                startInfo.ArgumentList.Add("--pid");
                startInfo.ArgumentList.Add(Environment.ProcessId.ToString());
                Process.Start(startInfo);
            }
            catch
            {
                // Updating is best effort; never block the editor from starting.
            }
        }

        // Avalonia configuration, don't remove; also used by visual designer.
        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Wgl], WglProfiles = [new(GlProfileType.OpenGL, 4, 6)] })
                .LogToTrace();
    }
}
