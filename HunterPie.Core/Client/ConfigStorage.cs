using System;
using System.IO;

namespace HunterPie.Core.Client;

internal static class ConfigStorage
{
    private static readonly Lazy<string> UserDirectory = new(() =>
        Prepare(ClientInfo.ClientPath, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));

    internal static string Root => UserDirectory.Value;

    internal static string Prepare(string installation, string localAppData)
    {
        if (!Path.IsPathFullyQualified(localAppData))
            throw new DirectoryNotFoundException("Local application data directory is unavailable.");

        string root = Path.Combine(localAppData, "HunterPie");
        Directory.CreateDirectory(root);
        Import(ClientConfig.CONFIG_NAME);
        Import(Path.Combine("internal", "feature-flags.json"));
        Import(Path.Combine("internal", "account_config.json"));
        return root;

        void Import(string relative)
        {
            string source = Path.Combine(installation, relative);
            string destination = Path.Combine(root, relative);
            if (File.Exists(destination) || !File.Exists(source))
                return;

            // Publish only a complete copy. Keep the original available for older builds.
            string directory = Path.GetDirectoryName(destination)!;
            Directory.CreateDirectory(directory);
            string temp = Path.Combine(directory, Path.GetRandomFileName());
            try
            {
                using (var input = File.OpenRead(source))
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                    input.CopyTo(output);

                File.Move(temp, destination);
            }
            catch (IOException) when (File.Exists(destination))
            {
                // Another instance finished importing first.
            }
            finally
            {
                File.Delete(temp);
            }
        }
    }
}
