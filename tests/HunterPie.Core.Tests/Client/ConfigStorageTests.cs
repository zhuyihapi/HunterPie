using HunterPie.Core.Client;
using HunterPie.Internal.Initializers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using HunterPie.Core.Crypto;
using HunterPie.DI;
using HunterPie.DI.Registry;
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

    // The normal startup registry handles secret fields. Never use real credentials in tests.
    private sealed class EmptySecrets : ICryptoService
    {
        public string Encrypt(string value) => string.Empty;
        public string Decrypt(string encrypted) => string.Empty;
    }

    [TestInitialize]
    public void Initialize() =>
        DependencyContainer.SetRegistry(new DependencyRegistry().WithSingle<ICryptoService>(_ => new EmptySecrets()));

    [TestCleanup]
    public void Cleanup()
    {
        DependencyContainer.SetRegistry(null!);
        Directory.Delete(_temp, true);
    }

    [TestMethod]
    public void FreshInstallCreatesUserSettingsWithoutWritingToInstallation()
    {
        string root = Prepare();
        Assert.AreEqual(Path.Combine(Local, "HunterPie"), root);
        string file = Path.Combine(root, "config.json");
        new ClientConfigMigrationInitializer().InitializeFile(file);
        var config = JObject.Parse(File.ReadAllText(file));
        Assert.AreEqual(4, (int)config["Version"]!);
        Assert.IsFalse((bool)config["Client"]!["EnableNativeModule"]!);
        Assert.IsFalse(Directory.Exists(Install));
        Assert.AreEqual(file, ConfigHelper.GetFullPath(file));
    }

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

    [TestMethod]
    public void LegacyUpgradeOnlyRewritesTheUserCopy()
    {
        Directory.CreateDirectory(Install);
        string old = Path.Combine(Install, "config.json");
        const string content = """{"Version":3,"Client":{"PollingRate":75,"EnableAutoUpdate":true,"SupporterSecretToken":"obsolete"}}""";
        File.WriteAllText(old, content);
        string file = Path.Combine(Prepare(), "config.json");
        new ClientConfigMigrationInitializer().InitializeFile(file);
        var config = JObject.Parse(File.ReadAllText(file));
        Assert.AreEqual(4, (int)config["Version"]!);
        Assert.AreEqual(75, (int)config["Client"]!["PollingRate"]!);
        Assert.IsNull(config["Client"]!["EnableAutoUpdate"]);
        Assert.IsNull(config["Client"]!["SupporterSecretToken"]);
        Assert.AreEqual(content, File.ReadAllText(old));
    }
}
