using HunterPie.Core.Client;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;

namespace HunterPie.Core.Tests.Client;

[TestClass]
[DoNotParallelize]
public class ConfigStorageTests
{
    private readonly string _temp = Directory.CreateTempSubdirectory("HunterPie-Config-").FullName;
    private string Install => Path.Combine(_temp, "Install");
    private string Local => Path.Combine(_temp, "Local");
    private string Prepare() => ConfigStorage.Prepare(Install, Local);

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_temp, true);

    [TestMethod]
    public void ImportCopiesOnlyKnownFilesAndPreservesBothCopiesOnRestart()
    {
        Directory.CreateDirectory(Path.Combine(Install, "internal"));
        foreach (string file in new[] { "config.json", "internal/feature-flags.json", "internal/account_config.json" })
            File.WriteAllText(Path.Combine(Install, file), "legacy");
        File.WriteAllText(Path.Combine(Install, "internal/other.json"), "unrelated");
        string root = Prepare();
        Assert.IsFalse(File.Exists(Path.Combine(root, "internal/other.json")));
        Assert.IsFalse(File.Exists(Path.Combine(root, "internal/account_config.json")));
        Assert.AreEqual("legacy", File.ReadAllText(Path.Combine(Install, "internal/account_config.json")));
        foreach (string file in new[] { "config.json", "internal/feature-flags.json" })
        {
            string destination = Path.Combine(root, file);
            Assert.AreEqual("legacy", File.ReadAllText(destination));
            File.WriteAllText(destination, "edited");
            Prepare();
            Assert.AreEqual("edited", File.ReadAllText(destination));
            Assert.AreEqual("legacy", File.ReadAllText(Path.Combine(Install, file)));
        }
    }

    [TestMethod]
    public void SeparateInstallationsShareUserConfiguration()
    {
        string path = Path.Combine(Prepare(), "config.json");
        File.WriteAllText(path, "existing");
        string second = Directory.CreateDirectory(Path.Combine(_temp, "new")).FullName;
        File.WriteAllText(Path.Combine(second, "config.json"), "packaged");
        string root = ConfigStorage.Prepare(second, Local);
        Assert.AreEqual("existing", File.ReadAllText(Path.Combine(root, "config.json")));
    }
}
