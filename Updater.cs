using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

enum UpdateResult { Current, Postponed, Started }

static class Updater
{
    const string Api = "https://api.github.com/repos/kingnate04/N8-Addon-Sync/releases/latest";
    const string Asset = "N8-Addon-Sync.exe";
    static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "N8AddonSync", "app");
    static readonly string Installed = Path.Combine(Folder, Asset);
    static readonly string Backup = Installed + ".previous";
    public static Version Current => Version.Parse(typeof(Updater).Assembly.GetName().Version!.ToString(3));

    public static bool Start(string[] args)
    {
        // Keep development builds independent of the installed app.
        if (!Distribution) return false;
        string running = Path.GetFullPath(Environment.ProcessPath!);
        try
        {
            Directory.CreateDirectory(Folder);
            if (args.Length == 2 && args[0] == "--apply" && int.TryParse(args[1], out int pid)
                && string.Equals(Path.GetDirectoryName(running), Folder, StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(running).StartsWith("update-", StringComparison.Ordinal))
            {
                Apply(running, pid);
                return true;
            }
            if (!string.Equals(running, Installed, StringComparison.OrdinalIgnoreCase))
            {
                if (!File.Exists(Installed)) File.Copy(running, Installed);
                Process.Start(Installed);
                return true;
            }
            if (args.Length == 1 && args[0] == "--updated") return false;
            foreach (var old in Directory.EnumerateFiles(Folder, "update-*.exe"))
            {
                try { File.Delete(old); } catch (IOException) { }
            }
            return Check().GetAwaiter().GetResult() == UpdateResult.Started;
        }
        catch (Exception ex)
        {
            // Offline users can still work with the current version.
            try { File.WriteAllText(Path.Combine(Folder, "update.log"), ex.Message); } catch (IOException) { }
            return false;
        }
    }

#if N8_DISTRIBUTION
    static readonly bool Distribution = true;
#else
    static readonly bool Distribution = false;
#endif

    public static async Task<UpdateResult> Check(Func<Version,bool>? confirm = null)
    {
        if (!Distribution) throw new InvalidOperationException("Use the published EXE to install updates.");
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("N8-Addon-Sync/" + Current);
        using var release = JsonDocument.Parse(await client.GetStringAsync(Api));
        var tag = release.RootElement.GetProperty("tag_name").GetString();
        if (tag == null || !tag.StartsWith("v", StringComparison.Ordinal) ||
            !Version.TryParse(tag[1..], out var latest)) throw new InvalidDataException("Invalid release version.");
        if (latest <= Current) return UpdateResult.Current;
        var asset = release.RootElement.GetProperty("assets").EnumerateArray()
            .Single(item => item.GetProperty("name").GetString() == Asset);
        string url = $"https://github.com/kingnate04/N8-Addon-Sync/releases/download/{tag}/{Asset}";
        if (asset.GetProperty("browser_download_url").GetString() != url) throw new InvalidDataException("Unexpected release URL.");
        var digest = asset.GetProperty("digest").GetString();
        if (digest == null || !digest.StartsWith("sha256:", StringComparison.Ordinal)) throw new InvalidDataException("Missing release checksum.");
        if (confirm != null && !confirm(latest)) return UpdateResult.Postponed;
        var candidate = Path.Combine(Folder, "update-" + Guid.NewGuid().ToString("N") + ".exe");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        using (var file = File.Create(candidate))
            await response.Content.CopyToAsync(file, timeout.Token);
        using (var file = File.OpenRead(candidate))
        {
            if (file.Length != asset.GetProperty("size").GetInt64() ||
                !Convert.ToHexString(SHA256.HashData(file)).Equals(digest[7..], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Update checksum mismatch.");
        }
        Process.Start(candidate, "--apply " + Environment.ProcessId);
        return UpdateResult.Started;
    }

    static void Apply(string running, int pid)
    {
        try
        {
            using var parent = Process.GetProcessById(pid);
            if (!parent.WaitForExit(15000)) return;
        }
        catch (ArgumentException) { }
        var staged = running + ".new";
        File.Copy(running, staged);
        bool replaced = false;
        try
        {
            File.Replace(staged, Installed, Backup);
            replaced = true;
            Process.Start(Installed, "--updated");
        }
        catch
        {
            if (replaced) File.Replace(Backup, Installed, null);
            Process.Start(Installed, "--updated");
        }
        finally { File.Delete(staged); }
    }
}
