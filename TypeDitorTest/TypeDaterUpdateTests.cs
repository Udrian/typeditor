using System.IO.Compression;
using System.Formats.Tar;
using TypeDitor.Models;

namespace TypeDitorTest;

public class TypeDaterUpdateTests
{
    [Fact]
    public void ReplacementStoresVersionAndRemovesBackup()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"typedater-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var target = Path.Combine(directory, "TypeDater.exe");
            var source = Path.Combine(directory, "download");
            File.WriteAllText(target, "old");
            File.WriteAllText(source, "new");

            TypeDaterUpdate.Replace(target, source, new Version(2, 0, 0));

            Assert.Equal("new", File.ReadAllText(target));
            Assert.Equal(new Version(2, 0, 0), TypeDaterUpdate.InstalledVersion(target));
            Assert.False(File.Exists(target + ".backup"));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void FailedReplacementRestoresOldExecutable()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"typedater-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var target = Path.Combine(directory, "TypeDater.exe");
            var source = Path.Combine(directory, "download");
            File.WriteAllText(target, "old");
            File.WriteAllText(source, "new");
            Directory.CreateDirectory(target + ".version");

            var error = Record.Exception(() => TypeDaterUpdate.Replace(target, source, new Version(2, 0, 0)));
            Assert.True(error is IOException or UnauthorizedAccessException);
            Assert.Equal("old", File.ReadAllText(target));
            Assert.False(File.Exists(target + ".new"));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void ArchiveExtractsOnlyTheUpdater()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"typedater-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var archive = Path.Combine(directory, "update.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                using var writer = new StreamWriter(zip.CreateEntry("TypeDater.exe").Open());
                writer.Write("updater");
            }
            var target = Path.Combine(directory, "TypeDater.exe");
            TypeDaterUpdate.ExtractExecutable(archive, target, true);
            Assert.Equal("updater", File.ReadAllText(target));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void ArchiveRejectsDuplicateExecutables()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"typedater-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var archive = Path.Combine(directory, "update.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                foreach (var name in new[] { "TypeDater.exe", "./TypeDater.exe" })
                {
                    using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                    writer.Write("updater");
                }
            }
            var target = Path.Combine(directory, "TypeDater.exe");
            Assert.Throws<InvalidDataException>(() => TypeDaterUpdate.ExtractExecutable(archive, target, true));
            Assert.False(File.Exists(target));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void LinuxArchiveExtractsUpdater()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"typedater-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var archive = Path.Combine(directory, "update.tar.gz");
            using (var file = File.Create(archive))
            using (var gzip = new GZipStream(file, CompressionMode.Compress))
            using (var writer = new TarWriter(gzip))
            using (var content = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("updater")))
            {
                writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "./TypeDater") { DataStream = content });
            }
            var target = Path.Combine(directory, "TypeDater");
            TypeDaterUpdate.ExtractExecutable(archive, target, false);
            Assert.Equal("updater", File.ReadAllText(target));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
