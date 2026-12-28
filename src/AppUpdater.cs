using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class ReleaseAssetInfo
{
    internal string Name;
    internal string DownloadUrl;
    internal long Size;
}

internal sealed class ReleaseInfo
{
    internal string TagName;
    internal Version ParsedVersion;
    internal string DisplayVersion;
    internal string HtmlUrl;
    internal string ReleaseNotes;
    internal bool Draft;
    internal bool Prerelease;
    internal readonly List<ReleaseAssetInfo> Assets = new List<ReleaseAssetInfo>();

    internal ReleaseAssetInfo FindInstallerAsset()
    {
        for (int i = 0; i < Assets.Count; i++)
        {
            string n = Assets[i].Name ?? "";
            if (n.StartsWith("ClipToolset-Setup", StringComparison.OrdinalIgnoreCase) &&
                n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return Assets[i];
        }
        return null;
    }

    internal ReleaseAssetInfo FindPortableAsset()
    {
        for (int i = 0; i < Assets.Count; i++)
        {
            string n = Assets[i].Name ?? "";
            if (n.StartsWith("ClipToolset-Portable", StringComparison.OrdinalIgnoreCase) &&
                n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                return Assets[i];
        }
        return null;
    }

    internal ReleaseAssetInfo FindChecksumsAsset()
    {
        for (int i = 0; i < Assets.Count; i++)
            if (string.Equals(Assets[i].Name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                return Assets[i];
        return null;
    }
}

internal static class AppUpdater
{
    internal const string RepoUrl = "https://github.com/psysht/ClipToolset";
    internal const string ReleasesPageUrl = "https://github.com/psysht/ClipToolset/releases/latest";
    const string LatestApiUrl = "https://api.github.com/repos/psysht/ClipToolset/releases/latest";
    const string TrustedDownloadPrefix = "https://github.com/psysht/ClipToolset/releases/download/";

    internal static string PendingExecutable { get; private set; }
    internal static string PendingArguments { get; private set; }

    static void ConfigureTls()
    {
        try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)12288; }
        catch { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; }
    }

    internal static void CleanupOldUpdateBinary()
    {
        try
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            CleanupOwnedUpdateBinaries(dir, Application.ExecutablePath);
        }
        catch { }
    }

    internal static void CleanupOwnedUpdateBinaries(string dir, string currentExecutable)
    {
        foreach (string marker in Directory.GetFiles(dir, "ClipToolset-update-*.pending"))
        {
            try
            {
                string markerName = Path.GetFileName(marker);
                string id = markerName.Substring("ClipToolset-update-".Length);
                id = id.Substring(0, id.Length - ".pending".Length);
                Guid parsed;
                if (id.Length != 32 || !Guid.TryParseExact(id, "N", out parsed) || File.ReadAllText(marker) != "ClipToolset portable update " + id) continue;
                string oldExe = Path.Combine(dir, "ClipToolset-update-" + id + ".exe");
                if (string.Equals(Path.GetFullPath(oldExe), Path.GetFullPath(currentExecutable), StringComparison.OrdinalIgnoreCase)) continue;
                if (File.Exists(oldExe)) File.Delete(oldExe);
                File.Delete(marker);
            }
            catch { }
        }
    }

    internal static void LaunchPendingIfAny()
    {
        if (string.IsNullOrEmpty(PendingExecutable)) return;
        try
        {
            var info = new ProcessStartInfo {
                FileName = PendingExecutable,
                Arguments = PendingArguments ?? "",
                UseShellExecute = true
            };
            Process.Start(info);
        }
        catch (Exception ex) { MessageBox.Show("Не удалось запустить обновление: " + ex.Message, "ClipToolset"); }
    }

    internal static bool IsInstalledDeployment(string appDirectory = null)
    {
        string dir = appDirectory ?? AppDomain.CurrentDomain.BaseDirectory;
        try
        {
            if (!Directory.Exists(dir)) return false;
            return Directory.GetFiles(dir, "unins*.exe").Length > 0 &&
                   Directory.GetFiles(dir, "unins*.dat").Length > 0;
        }
        catch { return false; }
    }

    internal static bool IsAllUsersDeployment(string appDirectory = null)
    {
        string dir = appDirectory ?? AppDomain.CurrentDomain.BaseDirectory;
        try { return IsInstalledDeployment(dir) && File.ReadAllText(Path.Combine(dir, "ClipToolset.install-mode")).Trim() == "1"; }
        catch (FileNotFoundException) { return false; }
    }

    internal static string DataDirectory(string appDirectory, string localAppData)
    {
        return IsInstalledDeployment(appDirectory)
            ? Path.Combine(localAppData, "ClipToolset", "data")
            : Path.Combine(appDirectory, "data");
    }

    internal static void SyncPortableDocuments(string appDirectory, HistoryStore store, string version)
    {
        const string key = "portable_documents_version";
        if (store.Setting(key, "") == version) return;
        var resources = new Dictionary<string, string> {
            { "README.md", "portable.README.md" },
            { "LICENSE.txt", "portable.LICENSE.txt" },
            { Path.Combine("docs", "USER_GUIDE.html"), "guide.USER_GUIDE.html" },
            { Path.Combine("docs", "USER_GUIDE.md"), "guide.USER_GUIDE.md" }
        };
        foreach (string resource in typeof(AppUpdater).Assembly.GetManifestResourceNames())
        {
            const string prefix = "guide.images.";
            if (resource.StartsWith(prefix, StringComparison.Ordinal))
                resources.Add(Path.Combine("docs", "images", resource.Substring(prefix.Length)), resource);
        }
        foreach (var item in resources)
        {
            byte[] updated;
            using (var source = typeof(AppUpdater).Assembly.GetManifestResourceStream(item.Value))
            {
                if (source == null) throw new InvalidDataException("В программе отсутствует " + item.Key + ".");
                using (var buffer = new MemoryStream()) { source.CopyTo(buffer); updated = buffer.ToArray(); }
            }
            string path = Path.Combine(appDirectory, item.Key);
            EnsureSafePortableDirectory(appDirectory, Path.GetDirectoryName(item.Key));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (File.Exists(path))
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Файл документа является ссылкой: " + path);
                byte[] existing = File.ReadAllBytes(path);
                bool equal = existing.Length == updated.Length;
                for (int i = 0; equal && i < existing.Length; i++) equal = existing[i] == updated[i];
                if (equal) continue;
                File.Copy(path, path + ".backup-" + Guid.NewGuid().ToString("N"));
            }
            File.WriteAllBytes(path, updated);
        }
        store.SetSetting(key, version);
    }

    internal static string PrepareDataDirectory(string appDirectory, string localAppData)
    {
        string destination = DataDirectory(appDirectory, localAppData);
        string legacy = Path.Combine(appDirectory, "data");
        if (!IsInstalledDeployment(appDirectory) || !Directory.Exists(legacy) ||
            string.Equals(Path.GetFullPath(legacy).TrimEnd('\\'), Path.GetFullPath(destination).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
            Directory.Exists(destination)) return destination;

        string parent = Path.GetDirectoryName(destination);
        Directory.CreateDirectory(parent);
        string staging = Path.Combine(parent, "data-migration-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyDataDirectory(legacy, staging);
            Directory.Move(staging, destination);
        }
        catch
        {
            if (Directory.Exists(staging)) try { Directory.Delete(staging, true); } catch { }
            throw;
        }
        return destination;
    }

    static void CopyDataDirectory(string source, string destination)
    {
        if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Не удалось перенести данные: папка содержит ссылку на другую папку.");
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.GetFiles(source))
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Не удалось перенести данные: папка содержит ссылку на файл.");
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        }
        foreach (string directory in Directory.GetDirectories(source))
            CopyDataDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
    }

    internal static Version ParseVersion(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new Version(0, 0, 0, 0);
        string cleaned = raw.Trim();
        if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned.Substring(1);
        int dash = cleaned.IndexOf('-');
        if (dash >= 0) cleaned = cleaned.Substring(0, dash);
        string[] parts = cleaned.Split('.');
        int[] nums = new int[4];
        for (int i = 0; i < 4 && i < parts.Length; i++)
        {
            int v;
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out v))
                return new Version(0, 0, 0, 0);
            nums[i] = v;
        }
        return new Version(nums[0], nums[1], nums[2], nums[3]);
    }

    internal static string FormatShortVersion(Version v)
    {
        if (v == null) return "0.0.0";
        return v.Revision > 0
            ? string.Format("{0}.{1}.{2}.{3}", v.Major, v.Minor, v.Build, v.Revision)
            : string.Format("{0}.{1}.{2}", v.Major, v.Minor, Math.Max(0, v.Build));
    }

    internal static Version CurrentVersion()
    {
        return ParseVersion(Application.ProductVersion);
    }

    internal static bool IsNewer(ReleaseInfo release, Version current = null)
    {
        if (release == null || release.Draft || release.Prerelease || release.ParsedVersion == null)
            return false;
        Version cur = current ?? CurrentVersion();
        return release.ParsedVersion.CompareTo(cur) > 0;
    }

    internal static bool IsTrustedDownloadUrl(string url)
    {
        return !string.IsNullOrEmpty(url) &&
               url.StartsWith(TrustedDownloadPrefix, StringComparison.OrdinalIgnoreCase);
    }

    internal static Dictionary<string, string> ParseSha256Sums(string content)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(content)) return map;
        string[] lines = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Length < 66) continue;
            int space = line.IndexOfAny(new[] { ' ', '\t' });
            if (space != 64) continue;
            string hash = line.Substring(0, 64).ToLowerInvariant();
            string file = line.Substring(space).Trim().TrimStart('*');
            if (!string.IsNullOrEmpty(file)) map[Path.GetFileName(file)] = hash;
        }
        return map;
    }

    internal static string ComputeFileSha256(string filePath)
    {
        using (var stream = File.OpenRead(filePath))
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }

    internal static async Task<ReleaseInfo> CheckLatestAsync(CancellationToken token)
    {
        ConfigureTls();
        return await Task.Run(delegate {
            var request = (HttpWebRequest)WebRequest.Create(LatestApiUrl);
            request.Method = "GET";
            request.UserAgent = "ClipToolset/" + FormatShortVersion(CurrentVersion());
            request.Accept = "application/vnd.github+json";
            request.Timeout = 15000;
            request.ReadWriteTimeout = 15000;
            using (token.Register(delegate { try { request.Abort(); } catch { } }))
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                string json = reader.ReadToEnd();
                return ParseReleaseJson(json);
            }
        }, token);
    }

    static async Task<string> DownloadTextAsync(string url, CancellationToken token)
    {
        if (!IsTrustedDownloadUrl(url)) throw new InvalidOperationException("Недоверенный URL файла контрольных сумм.");
        ConfigureTls();
        return await Task.Run(delegate {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.UserAgent = "ClipToolset/" + FormatShortVersion(CurrentVersion());
            request.Timeout = 15000;
            request.ReadWriteTimeout = 15000;
            using (token.Register(delegate { try { request.Abort(); } catch { } }))
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                return reader.ReadToEnd();
        }, token);
    }

    static async Task DownloadFileAsync(string url, string destinationPath, long expectedSize,
        Action<int> reportPercent, CancellationToken token)
    {
        if (!IsTrustedDownloadUrl(url))
            throw new InvalidOperationException("Недоверенный адрес загрузки обновления.");
        ConfigureTls();
        await Task.Run(delegate {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.UserAgent = "ClipToolset/" + FormatShortVersion(CurrentVersion());
            request.Timeout = 25000;
            request.ReadWriteTimeout = 25000;
            using (token.Register(delegate { try { request.Abort(); } catch { } }))
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var input = response.GetResponseStream())
            using (var output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                long total = response.ContentLength > 0 ? response.ContentLength : expectedSize;
                long received = 0;
                int lastPercent = -1;
                byte[] buffer = new byte[32768];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    output.Write(buffer, 0, read);
                    received += read;
                    if (total > 0 && reportPercent != null)
                    {
                        int pct = Math.Min(100, (int)(received * 100L / total));
                        if (pct != lastPercent) { lastPercent = pct; reportPercent(pct); }
                    }
                }
            }
        }, token);
    }

    internal static async Task DownloadAndStageUpdateAsync(ReleaseInfo release,
        Action<string, int> progress, CancellationToken token)
    {
        bool installed = IsInstalledDeployment();
        ReleaseAssetInfo asset = installed ? release.FindInstallerAsset() : release.FindPortableAsset();
        bool useInstaller = installed;
        if (asset == null)
            throw new InvalidOperationException("В релизе на GitHub не найден пакет обновления для вашей версии.");

        string stageDir = Path.Combine(Path.GetTempPath(), "ClipToolset-upd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stageDir);
        string downloadedFile = Path.Combine(stageDir, Path.GetFileName(asset.Name));

        try
        {
            if (progress != null) progress("Скачивание " + asset.Name + "…", 2);
            await DownloadFileAsync(asset.DownloadUrl, downloadedFile, asset.Size, delegate(int pct) {
                if (progress != null) progress("Скачивание " + asset.Name + " (" + pct + "%)…", pct);
            }, token);
            token.ThrowIfCancellationRequested();

            ReleaseAssetInfo sumsAsset = release.FindChecksumsAsset();
            if (sumsAsset == null) throw new InvalidDataException("В релизе отсутствует SHA256SUMS.txt.");
            if (progress != null) progress("Проверка контрольной суммы SHA-256…", 98);
            string sumsText = await DownloadTextAsync(sumsAsset.DownloadUrl, token);
            var sums = ParseSha256Sums(sumsText);
            string expectedHash;
            if (!sums.TryGetValue(asset.Name, out expectedHash))
                throw new InvalidDataException("Для пакета отсутствует контрольная сумма SHA-256.");
            string actualHash = ComputeFileSha256(downloadedFile);
            if (!string.Equals(expectedHash, actualHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Контрольная сумма скачанного файла не совпала с SHA256SUMS.txt.");
            token.ThrowIfCancellationRequested();

            if (useInstaller)
            {
                PendingExecutable = downloadedFile;
                PendingArguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /AUTORUN=1 " +
                    (IsAllUsersDeployment() ? "/ALLUSERS" : "/CURRENTUSER") +
                    " /DIR=\"" + AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\') + "\"";
            }
            else
            {
                if (progress != null) progress("Распаковка портативного обновления…", 99);
                ApplyPortableSwap(downloadedFile, stageDir);
                try { Directory.Delete(stageDir, true); } catch { }
            }
        }
        catch
        {
            try { Directory.Delete(stageDir, true); } catch { }
            throw;
        }
    }

    static void ApplyPortableSwap(string zipPath, string stageDir)
    {
        string extractDir = Path.Combine(stageDir, "extracted");
        ZipFile.ExtractToDirectory(zipPath, extractDir);
        string currentExe = Path.GetFullPath(Application.ExecutablePath);
        ApplyPortableFiles(extractDir, currentExe);
        PendingExecutable = currentExe;
        PendingArguments = "--cleanup-update";
    }

    internal static void ApplyPortableFiles(string extractDir, string currentExe)
    {
        string extractedExe = Path.Combine(extractDir, "ClipToolset.exe");
        if (!File.Exists(extractedExe) || new FileInfo(extractedExe).Length < 40960)
            throw new InvalidDataException("В скачанном архиве не найден корректный ClipToolset.exe.");

        currentExe = Path.GetFullPath(currentExe);
        string appDir = Path.GetDirectoryName(currentExe);
        string updateId = Guid.NewGuid().ToString("N");
        string backupExe = Path.Combine(appDir, "ClipToolset-update-" + updateId + ".exe");
        string marker = Path.Combine(appDir, "ClipToolset-update-" + updateId + ".pending");
        var names = new List<string> { "README.md", "LICENSE.txt" };
        string packageDocs = Path.Combine(extractDir, "docs");
        if (!Directory.Exists(packageDocs) || !File.Exists(Path.Combine(packageDocs, "USER_GUIDE.html")))
            throw new InvalidDataException("В архиве отсутствует локальное руководство.");
        CollectPortableDocs(packageDocs, "docs", names);
        string[] backups = new string[names.Count];
        bool[] attempted = new bool[names.Count];
        bool[] changed = new bool[names.Count];
        bool movedExe = false;
        bool installedExe = false;
        bool stagedExeCreated = false;
        bool markerCreated = false;
        string stagedExe = currentExe + ".new-" + Guid.NewGuid().ToString("N");

        CleanupOwnedUpdateBinaries(appDir, currentExe);
        foreach (string name in names)
            if (!File.Exists(Path.Combine(extractDir, name)))
                throw new InvalidDataException("В архиве обновления отсутствует " + name + ".");

        try
        {
            for (int i = 0; i < names.Count; i++)
            {
                string destination = Path.Combine(appDir, names[i]);
                if (Directory.Exists(destination)) throw new IOException("Путь занят папкой: " + destination);
                string parent = Path.GetDirectoryName(destination);
                EnsureSafePortableDirectory(appDir, Path.GetDirectoryName(names[i]));
                Directory.CreateDirectory(parent);
                if (File.Exists(destination) && (File.GetAttributes(destination) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Файл документа является ссылкой: " + destination);
                changed[i] = !File.Exists(destination) || !FilesEqual(destination, Path.Combine(extractDir, names[i]));
                if (!changed[i]) continue;
                if (File.Exists(destination))
                {
                    backups[i] = destination + ".backup-" + Guid.NewGuid().ToString("N");
                    File.Copy(destination, backups[i]);
                }
            }
            File.Copy(extractedExe, stagedExe);
            stagedExeCreated = true;
            using (var markerStream = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                markerCreated = true;
                using (var writer = new StreamWriter(markerStream)) writer.Write("ClipToolset portable update " + updateId);
            }
            File.Move(currentExe, backupExe);
            movedExe = true;
            File.Move(stagedExe, currentExe);
            stagedExeCreated = false;
            installedExe = true;
            for (int i = 0; i < names.Count; i++)
            {
                if (!changed[i]) continue;
                attempted[i] = true;
                File.Copy(Path.Combine(extractDir, names[i]), Path.Combine(appDir, names[i]), true);
            }
        }
        catch (Exception ex)
        {
            bool rollbackFailed = false;
            for (int i = 0; i < names.Count; i++)
            {
                if (!attempted[i]) continue;
                string destination = Path.Combine(appDir, names[i]);
                try
                {
                    if (backups[i] != null) File.Copy(backups[i], destination, true);
                    else if (File.Exists(destination)) File.Delete(destination);
                }
                catch { rollbackFailed = true; }
            }
            if (movedExe && File.Exists(backupExe))
            {
                try
                {
                    if (installedExe && File.Exists(currentExe)) File.Delete(currentExe);
                    if (!File.Exists(currentExe)) File.Move(backupExe, currentExe);
                    else rollbackFailed = true;
                }
                catch { rollbackFailed = true; }
            }
            if (rollbackFailed)
                throw new IOException("Не удалось полностью восстановить файлы после ошибки обновления. Резервные копии сохранены рядом с программой. " + ex.Message, ex);
            throw;
        }
        finally
        {
            if (stagedExeCreated) try { File.Delete(stagedExe); } catch { }
            if (markerCreated && !File.Exists(backupExe)) try { File.Delete(marker); } catch { }
        }
    }

    static void EnsureSafePortableDirectory(string root, string relative)
    {
        string current = root;
        if (string.IsNullOrEmpty(relative)) return;
        foreach (string part in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (part.Length == 0) continue;
            current = Path.Combine(current, part);
            if (Directory.Exists(current) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Папка документов является ссылкой: " + current);
        }
    }

    static void CollectPortableDocs(string directory, string relative, List<string> files)
    {
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Папка руководства содержит ссылку.");
        foreach (string file in Directory.GetFiles(directory))
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Руководство содержит ссылку на файл.");
            files.Add(Path.Combine(relative, Path.GetFileName(file)));
        }
        foreach (string child in Directory.GetDirectories(directory))
            CollectPortableDocs(child, Path.Combine(relative, Path.GetFileName(child)), files);
    }

    static bool FilesEqual(string first, string second)
    {
        var a = new FileInfo(first); var b = new FileInfo(second);
        if (a.Length != b.Length) return false;
        using (var left = a.OpenRead())
        using (var right = b.OpenRead())
        {
            int x, y;
            do { x = left.ReadByte(); y = right.ReadByte(); if (x != y) return false; } while (x != -1);
        }
        return true;
    }

    internal static ReleaseInfo ParseReleaseJson(string json)
    {
        var root = MiniJson.Parse(json) as Dictionary<string, object>;
        if (root == null) throw new InvalidDataException("Некорректный ответ GitHub API.");

        string tag = AsString(root, "tag_name");
        Version ver = ParseVersion(tag);
        var info = new ReleaseInfo {
            TagName = tag,
            ParsedVersion = ver,
            DisplayVersion = FormatShortVersion(ver),
            HtmlUrl = AsString(root, "html_url"),
            ReleaseNotes = AsString(root, "body"),
            Draft = AsBool(root, "draft"),
            Prerelease = AsBool(root, "prerelease")
        };

        object assetsObj;
        if (root.TryGetValue("assets", out assetsObj))
        {
            var list = assetsObj as List<object>;
            if (list != null)
            {
                foreach (object item in list)
                {
                    var dict = item as Dictionary<string, object>;
                    if (dict == null) continue;
                    info.Assets.Add(new ReleaseAssetInfo {
                        Name = AsString(dict, "name"),
                        DownloadUrl = AsString(dict, "browser_download_url"),
                        Size = AsLong(dict, "size")
                    });
                }
            }
        }
        return info;
    }

    static string AsString(Dictionary<string, object> map, string key)
    {
        object v;
        return map.TryGetValue(key, out v) && v != null ? v.ToString() : "";
    }

    static bool AsBool(Dictionary<string, object> map, string key)
    {
        object v;
        return map.TryGetValue(key, out v) && v is bool && (bool)v;
    }

    static long AsLong(Dictionary<string, object> map, string key)
    {
        object v;
        if (!map.TryGetValue(key, out v) || v == null) return 0;
        long result;
        return long.TryParse(v.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out result) ? result : 0;
    }

    sealed class MiniJson
    {
        readonly string src;
        int pos;

        MiniJson(string text) { src = text ?? ""; }

        internal static object Parse(string text)
        {
            var parser = new MiniJson(text);
            return parser.ReadValue();
        }

        void SkipWhitespace()
        {
            while (pos < src.Length && char.IsWhiteSpace(src[pos])) pos++;
        }

        object ReadValue()
        {
            SkipWhitespace();
            if (pos >= src.Length) return null;
            char c = src[pos];
            if (c == '{') return ReadObject();
            if (c == '[') return ReadArray();
            if (c == '"') return ReadString();
            if (c == 't' || c == 'f') return ReadBoolean();
            if (c == 'n') { pos += Math.Min(4, src.Length - pos); return null; }
            return ReadNumber();
        }

        Dictionary<string, object> ReadObject()
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            pos++; // '{'
            while (true)
            {
                SkipWhitespace();
                if (pos >= src.Length) break;
                if (src[pos] == '}') { pos++; break; }
                if (src[pos] == ',') { pos++; continue; }
                string key = ReadString();
                SkipWhitespace();
                if (pos < src.Length && src[pos] == ':') pos++;
                dict[key] = ReadValue();
            }
            return dict;
        }

        List<object> ReadArray()
        {
            var list = new List<object>();
            pos++; // '['
            while (true)
            {
                SkipWhitespace();
                if (pos >= src.Length) break;
                if (src[pos] == ']') { pos++; break; }
                if (src[pos] == ',') { pos++; continue; }
                list.Add(ReadValue());
            }
            return list;
        }

        string ReadString()
        {
            if (pos >= src.Length || src[pos] != '"') return "";
            pos++;
            var sb = new StringBuilder();
            while (pos < src.Length)
            {
                char c = src[pos++];
                if (c == '"') break;
                if (c == '\\' && pos < src.Length)
                {
                    char esc = src[pos++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (pos + 4 <= src.Length)
                            {
                                int code;
                                if (int.TryParse(src.Substring(pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                    sb.Append((char)code);
                                pos += 4;
                            }
                            break;
                        default: sb.Append(esc); break;
                    }
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        bool ReadBoolean()
        {
            if (src.Substring(pos).StartsWith("true", StringComparison.Ordinal)) { pos += 4; return true; }
            pos += Math.Min(5, src.Length - pos);
            return false;
        }

        string ReadNumber()
        {
            int start = pos;
            while (pos < src.Length && "-+0123456789.eE".IndexOf(src[pos]) >= 0) pos++;
            return src.Substring(start, pos - start);
        }
    }
}
