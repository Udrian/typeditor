using System.Reflection;
using TypeD.Models.Data;
using TypeD.Models.Interfaces;

namespace TypeDitor.Models.Interfaces
{
    internal interface IReleaseNotesModel : IModel
    {
        string AssemblyVersion(Assembly assembly);
        IReadOnlyList<ReleaseNotesSource> Sources(Project project);
        ReleaseNotesSource EngineSource();
        ReleaseNotesSource ModuleSource(TypeD.Models.Data.Module module);
        IReadOnlyList<ReleaseNotesSection> Pending(
            IEnumerable<ReleaseNotesSource> sources, IReadOnlyDictionary<string, string> acknowledged);
        ReleaseNotesSection History(ReleaseNotesSource source);
        Dictionary<string, string> ReadAcknowledged(string projectPath);
        void Acknowledge(string projectPath, IEnumerable<ReleaseNotesSection> sections);
    }
}
