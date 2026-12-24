using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;
using MsBox.Avalonia;
using MsBox.Avalonia.Enums;
using TypeD.Models.Interfaces;

namespace TypeDitor.Models
{
    internal static class TypeDaterUpdate
    {
        private const string ReleaseUrl = "https://api.github.com/repos/Udrian/typedater/releases/latest";
        private const long MaximumArchiveSize = 200L * 1024 * 1024;
        private static readonly HttpClient Client = CreateClient();

        private sealed record Release(Version Version, Uri Download, string Digest, bool IsZip);

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("TypeDitor");
            return client;
        }

        internal static async Task CheckAndLaunch(Func<Window> currentWindow, ILogModel log)
        {
            var directory = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
            var updater = Path.Combine(directory, OperatingSystem.IsWindows() ? "TypeDater.exe" : "TypeDater");
            if (!File.Exists(updater)) return;
            try
            {
                var release = await LatestRelease();
                var owner = currentWindow();
                if (release.Version > InstalledVersion(updater) && owner != null)
                {
                    var answer = await MessageBoxManager.GetMessageBoxStandard(
                        "TypeDater update available",
                        $"TypeDater {release.Version} is available. Update it before checking for TypeDitor updates?",
                        ButtonEnum.YesNo, Icon.Question).ShowWindowDialogAsync(owner);
                    if (answer == ButtonResult.Yes)
                    {
                        try { await DownloadAndReplace(release, updater); }
                        catch (Exception exception) when (IsUpdateError(exception))
                        {
                            log.Log($"Could not update TypeDater: {exception}");
                            owner = currentWindow();
                            if (owner != null)
                                await MessageBoxManager.GetMessageBoxStandard("TypeDater update",
                                    $"Could not update TypeDater: {exception.Message}\nThe existing updater will be used.",
                                    ButtonEnum.Ok, Icon.Warning).ShowWindowDialogAsync(owner);
                        }
                    }
                }
            }
            catch (Exception exception) when (IsUpdateError(exception))
            {
                log.Log($"TypeDater update check failed: {exception}");
            }
            if (currentWindow() == null) return;
            try
            {
                var start = new ProcessStartInfo { FileName = updater, WorkingDirectory = directory, UseShellExecute = true };
                start.ArgumentList.Add("--pid");
                start.ArgumentList.Add(Environment.ProcessId.ToString());
                if (Process.Start(start) == null) throw new InvalidOperationException("Could not start TypeDater.");
            }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                log.Log($"Could not start TypeDater: {exception}");
            }
        }

        private static bool IsUpdateError(Exception exception) => exception is HttpRequestException or TaskCanceledException
            or IOException or UnauthorizedAccessException or InvalidDataException or JsonException
            or System.ComponentModel.Win32Exception or InvalidOperationException or KeyNotFoundException or FormatException;

        internal static Version InstalledVersion(string updater)
        {
            var marker = updater + ".version";
            if (File.Exists(marker))
            {
                if (Version.TryParse(File.ReadAllText(marker).Trim(), out var recorded)) return recorded;
                throw new InvalidDataException("The installed TypeDater version is invalid.");
            }
            if (OperatingSystem.IsWindows())
            {
                var info = FileVersionInfo.GetVersionInfo(updater);
                if (Version.TryParse(info.FileVersion, out var version)) return version;
            }
            return new Version(1, 0, 0);
        }

        private static async Task<Release> LatestRelease()
        {
            using var response = await Client.GetAsync(ReleaseUrl);
            response.EnsureSuccessStatusCode();
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            var root = document.RootElement;
            if (!Version.TryParse(root.GetProperty("tag_name").GetString(), out var version))
                throw new InvalidDataException("The latest TypeDater release has an invalid version.");
            var architecture = RuntimeInformation.OSArchitecture switch
            {
                Architecture.X64 => "x64",
                Architecture.X86 => "x86",
                _ => throw new InvalidOperationException("No TypeDater release is available for this architecture.")
            };
            var windows = OperatingSystem.IsWindows();
            if (!windows && !OperatingSystem.IsLinux())
                throw new InvalidOperationException("No TypeDater release is available for this operating system.");
            var name = windows ? $"TypeDater-win-{architecture}.zip" : $"TypeDater-linux-{architecture}.tar.gz";
            foreach (var asset in root.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != name) continue;
                var url = new Uri(asset.GetProperty("browser_download_url").GetString());
                if (url.Scheme != Uri.UriSchemeHttps || url.Host != "github.com")
                    throw new InvalidDataException("The TypeDater download URL is invalid.");
                var digest = asset.GetProperty("digest").GetString();
                if (digest == null || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The TypeDater release does not provide a SHA-256 digest.");
                return new Release(version, url, digest[7..], windows);
            }
            throw new InvalidDataException($"The latest TypeDater release does not contain {name}.");
        }

        private static async Task DownloadAndReplace(Release release, string updater)
        {
            var temporary = Path.Combine(Path.GetTempPath(), $"typedater-update-{Guid.NewGuid():N}");
            Directory.CreateDirectory(temporary);
            try
            {
                var archive = Path.Combine(temporary, "release");
                using (var response = await Client.GetAsync(release.Download, HttpCompletionOption.ResponseHeadersRead))
                {
                    response.EnsureSuccessStatusCode();
                    if (response.Content.Headers.ContentLength > MaximumArchiveSize)
                        throw new InvalidDataException("The TypeDater archive is too large.");
                    using var input = await response.Content.ReadAsStreamAsync();
                    using var output = File.Create(archive);
                    var buffer = new byte[81920];
                    long total = 0;
                    int count;
                    while ((count = await input.ReadAsync(buffer)) != 0)
                    {
                        total += count;
                        if (total > MaximumArchiveSize) throw new InvalidDataException("The TypeDater archive is too large.");
                        await output.WriteAsync(buffer.AsMemory(0, count));
                    }
                }
                using (var stream = File.OpenRead(archive))
                {
                    var digest = Convert.ToHexString(await SHA256.HashDataAsync(stream));
                    if (!digest.Equals(release.Digest, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The TypeDater download did not match its release digest.");
                }
                var staged = Path.Combine(temporary, Path.GetFileName(updater));
                ExtractExecutable(archive, staged, release.IsZip);
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(staged, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                        | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                var helper = new ProcessStartInfo
                {
                    FileName = Environment.ProcessPath,
                    WorkingDirectory = Path.GetDirectoryName(updater),
                    UseShellExecute = OperatingSystem.IsWindows(),
                    Verb = OperatingSystem.IsWindows() && !CanWrite(Path.GetDirectoryName(updater)) ? "runas" : ""
                };
                helper.ArgumentList.Add("--replace-typedater");
                helper.ArgumentList.Add(staged);
                helper.ArgumentList.Add(release.Version.ToString());
                var errorPath = Path.Combine(temporary, "error.txt");
                helper.ArgumentList.Add(errorPath);
                using var process = Process.Start(helper) ?? throw new InvalidOperationException("Could not start the update helper.");
                await process.WaitForExitAsync();
                if (process.ExitCode != 0)
                    throw new InvalidOperationException(File.Exists(errorPath)
                        ? File.ReadAllText(errorPath)
                        : $"Could not replace TypeDater (helper exit code {process.ExitCode}).");
            }
            finally
            {
                Directory.Delete(temporary, recursive: true);
            }
        }

        private static bool CanWrite(string directory)
        {
            var probe = Path.Combine(directory, $".typedater-{Guid.NewGuid():N}.tmp");
            try
            {
                using (File.Create(probe)) { }
                File.Delete(probe);
                return true;
            }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static void ExtractExecutable(string archive, string destination, bool zip)
        {
            var expected = Path.GetFileName(destination);
            if (zip)
            {
                using var source = ZipFile.OpenRead(archive);
                var entries = source.Entries.Where(entry => entry.FullName.Replace('\\', '/').TrimStart('.', '/') == expected).ToArray();
                if (entries.Length != 1 || entries[0].Length <= 0 || entries[0].Length > MaximumArchiveSize)
                    throw new InvalidDataException("The TypeDater archive does not contain exactly one executable.");
                entries[0].ExtractToFile(destination);
            }
            else
            {
                using var input = File.OpenRead(archive);
                using var gzip = new GZipStream(input, CompressionMode.Decompress);
                using var reader = new TarReader(gzip);
                TarEntry entry;
                var found = false;
                while ((entry = reader.GetNextEntry()) != null)
                {
                    if (entry.Name.TrimStart('.', '/') != expected) continue;
                    if (found || entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)
                        || entry.Length <= 0 || entry.Length > MaximumArchiveSize)
                        throw new InvalidDataException("The TypeDater archive contains an invalid executable.");
                    using var output = File.Create(destination);
                    entry.DataStream.CopyTo(output);
                    found = true;
                }
                if (!found) throw new InvalidDataException("The TypeDater archive does not contain the executable.");
            }
        }

        internal static int ReplaceFromHelper(string[] args)
        {
            try
            {
                if (args.Length != 4 || !Version.TryParse(args[2], out var version))
                    throw new ArgumentException("Invalid TypeDater update arguments.");
                var directory = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
                var target = Path.Combine(directory, OperatingSystem.IsWindows() ? "TypeDater.exe" : "TypeDater");
                if (!File.Exists(target) || !File.Exists(args[1]))
                    throw new FileNotFoundException("The TypeDater update or installed executable is missing.");
                foreach (var process in Process.GetProcessesByName("TypeDater"))
                {
                    using (process)
                    {
                        string path;
                        try { path = process.MainModule?.FileName; }
                        catch (System.ComponentModel.Win32Exception) { continue; }
                        catch (InvalidOperationException) { continue; }
                        if (!string.Equals(path, target, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                            continue;
                        if (!process.CloseMainWindow() || !process.WaitForExit(10000))
                            throw new IOException("An existing TypeDater process could not be closed.");
                    }
                }
                Replace(target, args[1], version);
                return 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
                if (args.Length == 4)
                {
                    try { File.WriteAllText(args[3], exception.Message); }
                    catch (IOException error) { Console.Error.WriteLine(error); }
                    catch (UnauthorizedAccessException error) { Console.Error.WriteLine(error); }
                }
                return 1;
            }
        }

        internal static void Replace(string target, string source, Version version)
        {
            var staged = target + ".new";
            var backup = target + ".backup";
            var stagedVersion = target + ".version.new";
            if (File.Exists(staged) || File.Exists(backup) || File.Exists(stagedVersion))
                throw new IOException("An unfinished TypeDater replacement already exists.");
            try
            {
                File.Copy(source, staged);
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(staged, File.GetUnixFileMode(source));
                File.WriteAllText(stagedVersion, version.ToString());
                File.Replace(staged, target, backup);
                try
                {
                    File.Move(stagedVersion, target + ".version", overwrite: true);
                }
                catch
                {
                    File.Replace(backup, target, null);
                    throw;
                }
                File.Delete(backup);
            }
            finally
            {
                if (File.Exists(staged)) File.Delete(staged);
                if (File.Exists(stagedVersion)) File.Delete(stagedVersion);
            }
        }
    }
}
