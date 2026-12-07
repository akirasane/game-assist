using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace GameAssist;

record Release(Version Version, string Url, string Sha256);

/// <summary>Finds a newer GitHub release and unpacks it over the running app.</summary>
static class Updater
{
    const string Latest = "https://api.github.com/repos/akirasane/game-assist/releases/latest";
    const string Old = ".update-old"; // Windows lets a running file be renamed, not overwritten
    static readonly HttpClient Http = new() { DefaultRequestHeaders = { { "User-Agent", "GameAssist" } } };

    public static async Task<Release?> Check() =>
        Parse(await Http.GetStringAsync(Latest), typeof(Updater).Assembly.GetName().Version!);

    static Release? Parse(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString()?.TrimStart('v');
        if (!Version.TryParse(tag, out var version) || version <= current) return null;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
            if (asset.GetProperty("name").GetString()?.EndsWith("-win-x64.zip") == true
                && asset.TryGetProperty("digest", out var d) && d.GetString() is { } digest && digest.StartsWith("sha256:"))
                return new Release(version, asset.GetProperty("browser_download_url").GetString()!, digest[7..]);
        return null; // nothing we can verify
    }

    // Kept in memory: a temp file could be swapped between the hash check and the unpack, and we run as admin.
    public static async Task Install(Release release)
    {
        Unpack(await Http.GetByteArrayAsync(release.Url), release.Sha256, AppContext.BaseDirectory);
        Setup.SetVersion(release.Version);
    }

    public static void Unpack(byte[] zip, string sha256, string folder)
    {
        if (!Convert.ToHexString(SHA256.HashData(zip)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("the download does not match the release checksum");

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        using var archive = new ZipArchive(new MemoryStream(zip));
        var done = new List<string>();
        try
        {
            foreach (var entry in archive.Entries.Where(e => e.Name != ""))
            {
                var target = Path.GetFullPath(Path.Combine(root, entry.FullName));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("bad path in the zip");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (File.Exists(target)) File.Move(target, target + Old, true);
                done.Add(target);
                entry.ExtractToFile(target);
            }
        }
        catch
        {
            // Half an update may not start; put every file back.
            foreach (var target in done)
                if (File.Exists(target + Old)) File.Move(target + Old, target, true);
                else File.Delete(target);
            throw;
        }
    }

    /// <summary>Removes the files the last update replaced.</summary>
    public static void Cleanup()
    {
        foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, "*" + Old))
            try { File.Delete(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // still closing, next start gets it
    }

    public static void SelfTest()
    {
        static void Check(bool ok, string what) { if (!ok) throw new Exception("self-test failed: " + what); }

        const string json = """{"tag_name":"v0.1.10","assets":[{"name":"a-win-x64.zip","browser_download_url":"u","digest":"sha256:ab"}]}""";
        Check(Parse(json, new Version("0.1.9.0")) == new Release(new Version("0.1.10"), "u", "ab"), "newer release");
        Check(Parse(json, new Version("0.1.10.0")) == null, "same release");
        Check(Parse(json.Replace("sha256:ab", ""), new Version("0.1.9")) == null, "release without checksum");

        var folder = Directory.CreateTempSubdirectory("GameAssist-test").FullName;
        try
        {
            var app = Path.Combine(folder, "app.dll");
            File.WriteAllText(app, "old");

            static byte[] Zip(params string[] names)
            {
                var stream = new MemoryStream();
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
                    foreach (var name in names)
                        using (var writer = new StreamWriter(archive.CreateEntry(name).Open())) writer.Write("new");
                return stream.ToArray();
            }
            bool Rejected(byte[] zip, string hash)
            {
                try { Unpack(zip, hash, folder); return false; }
                catch (InvalidDataException) { return true; }
            }
            static string Hash(byte[] zip) => Convert.ToHexString(SHA256.HashData(zip));

            var good = Zip("app.dll");
            Check(Rejected(good, "00") && File.ReadAllText(app) == "old", "wrong checksum");
            var escape = Zip("app.dll", "../escape.dll");
            Check(Rejected(escape, Hash(escape)) && File.ReadAllText(app) == "old", "rollback after a bad path");
            Check(!Rejected(good, Hash(good)) && File.ReadAllText(app) == "new", "update");
        }
        finally { Directory.Delete(folder, true); }
    }
}
