using Avalonia;
using Avalonia.OpenGL;
using System;
using System.IO;
using TypeDitor.Models;

namespace TypeDitor
{
    class Program
    {
        // Initialization code. Don't use any Avalonia, third-party APIs or any
        // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
        // yet and stuff might break.
        [STAThread]
        public static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--replace-typedater")
            {
                Environment.ExitCode = TypeDaterUpdate.ReplaceFromHelper(args);
                return;
            }
            BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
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
