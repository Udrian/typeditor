using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TypeD.Models.Data;
using TypeD.Models.Interfaces;
using TypeDitor.Models.Interfaces;

namespace TypeDitor.Models
{
    internal sealed record ReleaseNotesSource(string Id, string Name, string Version, string Path, bool IsLocal);

    internal sealed class ReleaseNotesEntry
    {
        public string Version { get; set; }
        public string[] Features { get; set; } = Array.Empty<string>();
        public string[] Fixes { get; set; } = Array.Empty<string>();
        public string[] BreakingChanges { get; set; } = Array.Empty<string>();
    }

    internal sealed class ReleaseNotesDocument
    {
        public ReleaseNotesEntry[] Releases { get; set; }
    }

    internal sealed class ReleaseNotesSection
    {
        public ReleaseNotesSource Source { get; init; }
        public string Title { get; init; }
        public string Body { get; set; }
        public bool Available { get; init; }
    }

    internal sealed class ReleaseNotesModel : IReleaseNotesModel
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
        private readonly string _storageDirectory;

        public ReleaseNotesModel() { }

        internal ReleaseNotesModel(string storageDirectory)
        {
            _storageDirectory = storageDirectory;
        }

        public void Init(IResourceModel resourceModel)
        {
        }

        public string AssemblyVersion(Assembly assembly)
        {
            var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrEmpty(informational))
                return informational.Split('+')[0];
            var version = assembly.GetName().Version;
            return version == null ? "Unknown" :
                $"{version.Major}.{version.Minor}{(version.Build >= 0 ? $".{version.Build}" : string.Empty)}";
        }

        public IReadOnlyList<ReleaseNotesSource> Sources(Project project)
        {
            var sources = new List<ReleaseNotesSource>
            {
                new("editor:typeditor", "TypeDitor", AssemblyVersion(typeof(View.MainWindow).Assembly),
                    Path.Combine(AppContext.BaseDirectory, "release-notes.json"), false),
                EngineSource()
            };
            if (project?.Modules != null)
                sources.AddRange(project.Modules.Select(ModuleSource));
            return sources;
        }

        public ReleaseNotesSource EngineSource() => new(
            "editor:typed", "TypeD", AssemblyVersion(typeof(Project).Assembly),
            Path.Combine(AppContext.BaseDirectory, "TypeD.release-notes.json"), false);

        public ReleaseNotesSource ModuleSource(TypeD.Models.Data.Module module) => new(
            $"module:{module.Author}/{module.Name}".ToUpperInvariant(),
            module.Name,
            module.IsLocal ? module.TypeO?.Version ?? "Local" : module.Version,
            Path.Combine(module.ModulePath, "release-notes.json"),
            module.IsLocal);

        public IReadOnlyList<ReleaseNotesSection> Pending(
            IEnumerable<ReleaseNotesSource> sources, IReadOnlyDictionary<string, string> acknowledged)
        {
            var sections = new List<ReleaseNotesSection>();
            foreach (var source in sources.Where(source => !source.IsLocal))
            {
                acknowledged.TryGetValue(source.Id, out var previous);
                if (string.Equals(previous, source.Version, StringComparison.OrdinalIgnoreCase))
                    continue;
                var section = ForUpdate(source, previous);
                if (section != null)
                    sections.Add(section);
            }
            return sections;
        }

        public ReleaseNotesSection History(ReleaseNotesSource source)
        {
            if (!TryLoad(source, out var entries, out var error, out _))
                return Unavailable(source, error);
            return entries.Length == 0
                ? Unavailable(source, "No release notes are available.")
                : Section(source, entries, true);
        }

        public Dictionary<string, string> ReadAcknowledged(string projectPath) =>
            new ReleaseNotesStore(projectPath, _storageDirectory).Read();

        public void Acknowledge(string projectPath, IEnumerable<ReleaseNotesSection> sections) =>
            new ReleaseNotesStore(projectPath, _storageDirectory).Acknowledge(sections);

        private static ReleaseNotesSection ForUpdate(ReleaseNotesSource source, string previous)
        {
            if (!TryLoad(source, out var entries, out var error, out var missing))
                return missing ? null : Unavailable(source, error);
            var currentIndex = Array.FindIndex(entries, entry =>
                string.Equals(entry.Version, source.Version, StringComparison.OrdinalIgnoreCase));
            if (currentIndex < 0)
                return null;

            var selected = new List<ReleaseNotesEntry> { entries[currentIndex] };
            var historyMissing = false;
            if (!string.IsNullOrEmpty(previous))
            {
                var previousIndex = Array.FindIndex(entries, entry =>
                    string.Equals(entry.Version, previous, StringComparison.OrdinalIgnoreCase));
                if (previousIndex > currentIndex)
                    selected.AddRange(entries.Skip(currentIndex + 1).Take(previousIndex - currentIndex - 1));
                else if (previousIndex < 0 && Version.TryParse(previous, out var previousVersion)
                    && Version.TryParse(source.Version, out var currentVersion) && currentVersion > previousVersion)
                {
                    selected.AddRange(entries.Skip(currentIndex + 1).Where(entry =>
                        Version.TryParse(entry.Version, out var version) && version > previousVersion));
                    historyMissing = true;
                }
                else if (previousIndex < 0 && (!Version.TryParse(previous, out var oldVersion)
                    || !Version.TryParse(source.Version, out var newVersion) || newVersion > oldVersion))
                    historyMissing = true;
            }
            var section = Section(source, selected, !historyMissing);
            if (historyMissing)
                section.Body += $"{Environment.NewLine}{Environment.NewLine}Earlier release notes are incomplete; the last acknowledged version {previous} is missing.";
            return section;
        }

        private static bool TryLoad(ReleaseNotesSource source, out ReleaseNotesEntry[] entries, out string error, out bool missing)
        {
            entries = null;
            error = null;
            missing = false;
            try
            {
                var document = JsonSerializer.Deserialize<ReleaseNotesDocument>(File.ReadAllText(source.Path), JsonOptions);
                if (document?.Releases == null || document.Releases.Any(entry =>
                        entry == null || string.IsNullOrWhiteSpace(entry.Version)
                        || entry.Features == null || entry.Fixes == null || entry.BreakingChanges == null
                        || entry.Features.Concat(entry.Fixes).Concat(entry.BreakingChanges).Any(string.IsNullOrWhiteSpace))
                    || document.Releases.Select(entry => entry.Version).Distinct(StringComparer.OrdinalIgnoreCase).Count() != document.Releases.Length)
                    throw new JsonException("The release notes have invalid or duplicate entries.");
                for (var i = 1; i < document.Releases.Length; i++)
                {
                    if (Version.TryParse(document.Releases[i - 1].Version, out var newer)
                        && Version.TryParse(document.Releases[i].Version, out var older) && newer < older)
                        throw new JsonException("Release notes must be ordered newest first.");
                }
                entries = document.Releases;
                return true;
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                missing = true;
                error = "Release notes are not included with this version.";
                return false;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                Trace.TraceWarning($"Could not read release notes for {source.Name}: {exception}");
                error = $"Could not read release notes: {exception.Message}";
                return false;
            }
        }

        private static ReleaseNotesSection Unavailable(ReleaseNotesSource source, string message) => new()
        {
            Source = source,
            Title = $"{source.Name} {source.Version}",
            Body = message,
            Available = false
        };

        private static ReleaseNotesSection Section(ReleaseNotesSource source, IEnumerable<ReleaseNotesEntry> entries, bool available)
        {
            var text = new StringBuilder();
            foreach (var entry in entries)
            {
                if (text.Length > 0) text.AppendLine();
                text.AppendLine($"Version {entry.Version}");
                Append("Breaking changes", entry.BreakingChanges);
                Append("Features", entry.Features);
                Append("Fixes", entry.Fixes);
                if (entry.BreakingChanges.Length + entry.Features.Length + entry.Fixes.Length == 0)
                    text.AppendLine("No changes listed.");
            }
            return new ReleaseNotesSection
            {
                Source = source,
                Title = $"{source.Name} {source.Version}",
                Body = text.ToString().TrimEnd(),
                Available = available
            };

            void Append(string heading, IEnumerable<string> values)
            {
                var list = values.ToArray();
                if (list.Length == 0) return;
                text.AppendLine(heading + ":");
                foreach (var value in list) text.AppendLine("  - " + value);
            }
        }
    }

    internal sealed class ReleaseNotesStore
    {
        private readonly string _path;
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        public ReleaseNotesStore(string projectPath, string directory = null)
        {
            var canonical = Path.GetFullPath(projectPath);
            if (OperatingSystem.IsWindows()) canonical = canonical.ToUpperInvariant();
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
            _path = Path.Combine(directory ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TypeO", "ReleaseNotes"), key + ".json");
        }

        public Dictionary<string, string> Read()
        {
            if (!File.Exists(_path))
                return new Dictionary<string, string>(StringComparer.Ordinal);
            var values = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_path));
            if (values == null || values.Any(value => string.IsNullOrWhiteSpace(value.Key) || string.IsNullOrWhiteSpace(value.Value)))
                throw new JsonException("The release notes acknowledgement file is invalid.");
            return new Dictionary<string, string>(values, StringComparer.Ordinal);
        }

        public void Acknowledge(IEnumerable<ReleaseNotesSection> sections)
        {
            var values = Read();
            foreach (var section in sections.Where(section => !section.Source.IsLocal))
                values[section.Source.Id] = section.Source.Version;
            Directory.CreateDirectory(Path.GetDirectoryName(_path));
            var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(values, JsonOptions));
                File.Move(temporary, _path, true);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
    }
}
