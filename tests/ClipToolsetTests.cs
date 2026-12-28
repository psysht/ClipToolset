using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class ClipToolsetTests
{
    [DllImport("winsqlite3.dll", CharSet = CharSet.Unicode)] static extern int sqlite3_open16(string path, out IntPtr db);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3.dll", CharSet = CharSet.Unicode)] static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int bytes, out IntPtr stmt, IntPtr tail);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_bind_blob(IntPtr stmt, int index, byte[] value, int bytes, IntPtr destructor);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_step(IntPtr stmt);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    static int passed;

    [STAThread]
    static int Main()
    {
        try
        {
            TestIconsAndThemes();
            TestShortcuts();
            TestEmojiCatalog();
            TestMarkupToolsAndHandles();
            TestHistoryStoreFiltersAndMigration();
            TestAutomaticCompaction();
            TestOcrHelpers();
            TestPlacementAndZoom();
            TestUpdaterMetadata();
            TestPortableUpdateFiles();
            TestPortableDocumentSync();
            TestUiFormsConstruction();
            Console.WriteLine("ALL TESTS PASSED (" + passed + " assertions).");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("TEST FAILED: " + ex);
            return 1;
        }
    }

    static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Assertion failed: " + message);
        passed++;
    }

    static void TestUpdaterMetadata()
    {
        var release = AppUpdater.ParseReleaseJson("{\"tag_name\":\"v1.3.0\",\"body\":\"Changes\",\"draft\":false,\"prerelease\":false,\"assets\":[{\"name\":\"ClipToolset-Setup-v1.3.0.exe\",\"browser_download_url\":\"https://github.com/psysht/ClipToolset/releases/download/v1.3.0/setup.exe\",\"size\":123},{\"name\":\"SHA256SUMS.txt\"}]}");
        Assert(AppUpdater.IsNewer(release, new Version(1, 2, 1, 0)), "new release detected");
        Assert(release.FindInstallerAsset() != null && release.FindChecksumsAsset() != null, "release assets parsed");
        Assert(release.FindPortableAsset() == null, "missing portable asset detected");
        Assert(AppUpdater.IsTrustedDownloadUrl(release.FindInstallerAsset().DownloadUrl), "GitHub download trusted");
        Assert(!AppUpdater.IsTrustedDownloadUrl("https://github.com.evil.example/psysht/ClipToolset/releases/download/x"), "untrusted download rejected");
        var sums = AppUpdater.ParseSha256Sums(new string('a', 64) + "  ClipToolset-Setup-v1.3.0.exe\n");
        Assert(sums.ContainsKey("ClipToolset-Setup-v1.3.0.exe"), "checksum parsed");
        string formatted = UpdateDialog.FormatReleaseNotes("### Что нового\n- **Исправление** `Ctrl+V`\n[Подробности](https://example.com)");
        Assert(formatted.Contains("Что нового") && formatted.Contains("• Исправление Ctrl+V") && formatted.Contains("Подробности (https://example.com)") && !formatted.Contains("###") && !formatted.Contains("**"), "release notes formatting preserves text and links");
        string dir = Path.Combine(Path.GetTempPath(), "ClipToolset-mode-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            string profile = Path.Combine(dir, "profile");
            Assert(AppUpdater.DataDirectory(dir, profile) == Path.Combine(dir, "data"), "portable data stays alongside executable");
            File.WriteAllText(Path.Combine(dir, "unins000.exe"), "");
            File.WriteAllText(Path.Combine(dir, "unins000.dat"), "");
            Assert(AppUpdater.DataDirectory(dir, profile) == Path.Combine(profile, "ClipToolset", "data"), "per-user installation uses profile data");
            Directory.CreateDirectory(Path.Combine(dir, "data", "images"));
            File.WriteAllText(Path.Combine(dir, "data", "history.sqlite"), "legacy history");
            File.WriteAllText(Path.Combine(dir, "data", "images", "image.png"), "image");
            string migrated = AppUpdater.PrepareDataDirectory(dir, profile);
            Assert(File.ReadAllText(Path.Combine(migrated, "history.sqlite")) == "legacy history" && File.Exists(Path.Combine(migrated, "images", "image.png")), "legacy history and images copied");
            File.WriteAllText(Path.Combine(migrated, "history.sqlite"), "new history");
            AppUpdater.PrepareDataDirectory(dir, profile);
            Assert(File.ReadAllText(Path.Combine(migrated, "history.sqlite")) == "new history" && File.Exists(Path.Combine(dir, "data", "history.sqlite")), "existing data preserved and original retained");
            File.WriteAllText(Path.Combine(dir, "ClipToolset.install-mode"), "1");
            Assert(AppUpdater.DataDirectory(dir, profile) == Path.Combine(profile, "ClipToolset", "data"), "all-users installation uses per-user data");
        }
        finally { Directory.Delete(dir, true); }
    }

    static void TestPortableUpdateFiles()
    {
        string root = Path.Combine(Path.GetTempPath(), "ClipToolset-portable-" + Guid.NewGuid().ToString("N"));
        try
        {
            string app = Path.Combine(root, "app"), extracted = Path.Combine(root, "package");
            Directory.CreateDirectory(app);
            Directory.CreateDirectory(extracted);
            Directory.CreateDirectory(Path.Combine(app, "data"));
            string exe = Path.Combine(app, "ClipToolset.exe");
            File.WriteAllText(exe, "old executable");
            File.WriteAllText(Path.Combine(app, "README.md"), "user readme");
            File.WriteAllText(Path.Combine(app, "LICENSE.txt"), "old license");
            File.WriteAllText(Path.Combine(app, "data", "history.sqlite"), "history");
            File.WriteAllBytes(Path.Combine(extracted, "ClipToolset.exe"), new byte[50000]);
            File.WriteAllText(Path.Combine(extracted, "README.md"), "new readme");
            Directory.CreateDirectory(Path.Combine(extracted, "docs", "images"));
            File.WriteAllText(Path.Combine(extracted, "docs", "USER_GUIDE.html"), "new guide");
            File.WriteAllText(Path.Combine(extracted, "docs", "images", "sample.png"), "new image");
            bool missingRejected = false;
            try { AppUpdater.ApplyPortableFiles(extracted, exe); }
            catch (InvalidDataException) { missingRejected = true; }
            Assert(missingRejected && File.ReadAllText(exe) == "old executable" &&
                File.ReadAllText(Path.Combine(app, "README.md")) == "user readme", "missing document leaves portable files unchanged");
            File.WriteAllText(Path.Combine(extracted, "LICENSE.txt"), "new license");
            Directory.CreateDirectory(Path.Combine(app, "docs"));
            File.WriteAllText(Path.Combine(app, "docs", "USER_GUIDE.html"), "personal changes");
            File.WriteAllText(Path.Combine(app, "docs", "my-notes.txt"), "keep");
            File.WriteAllText(Path.Combine(app, "ClipToolset-update.exe"), "user file");
            string unrelatedId = Guid.NewGuid().ToString("N");
            string unrelated = Path.Combine(app, "ClipToolset-update-" + unrelatedId + ".exe");
            File.WriteAllText(unrelated, "unrelated executable");
            File.WriteAllText(Path.Combine(app, "ClipToolset-update-" + unrelatedId + ".pending"), "not an update marker");
            string failedApp = Path.Combine(root, "failed-app");
            Directory.CreateDirectory(failedApp);
            string failedExe = Path.Combine(failedApp, "ClipToolset.exe");
            string lockedLicense = Path.Combine(failedApp, "LICENSE.txt");
            File.WriteAllText(failedExe, "original executable");
            File.WriteAllText(Path.Combine(failedApp, "README.md"), "original readme");
            File.WriteAllText(lockedLicense, "original license");
            File.SetAttributes(lockedLicense, FileAttributes.ReadOnly);
            bool updateFailed = false;
            try { AppUpdater.ApplyPortableFiles(extracted, failedExe); }
            catch (Exception ex) { if (ex is IOException || ex is UnauthorizedAccessException) updateFailed = true; else throw; }
            finally { File.SetAttributes(lockedLicense, FileAttributes.Normal); }
            Assert(updateFailed && File.ReadAllText(failedExe) == "original executable" &&
                File.ReadAllText(Path.Combine(failedApp, "README.md")) == "original readme" &&
                File.ReadAllText(lockedLicense) == "original license", "failed document update restores original files");
            AppUpdater.ApplyPortableFiles(extracted, exe);
            string[] oldExecutables = Array.FindAll(Directory.GetFiles(app, "ClipToolset-update-*.exe"), path => path != unrelated);
            Assert(new FileInfo(exe).Length == 50000 && oldExecutables.Length == 1 && File.ReadAllText(oldExecutables[0]) == "old executable", "portable executable replaced with owned backup");
            Assert(File.ReadAllText(Path.Combine(app, "README.md")) == "new readme" &&
                File.ReadAllText(Path.Combine(app, "LICENSE.txt")) == "new license", "portable documents updated");
            string[] readmeBackups = Directory.GetFiles(app, "README.md.backup-*");
            string[] licenseBackups = Directory.GetFiles(app, "LICENSE.txt.backup-*");
            Assert(readmeBackups.Length == 1 && File.ReadAllText(readmeBackups[0]) == "user readme" &&
                licenseBackups.Length == 1 && File.ReadAllText(licenseBackups[0]) == "old license", "portable document backups preserve originals");
            Assert(File.ReadAllText(Path.Combine(app, "data", "history.sqlite")) == "history", "portable data remains unchanged");
            Assert(File.ReadAllText(Path.Combine(app, "docs", "USER_GUIDE.html")) == "new guide" &&
                File.ReadAllText(Path.Combine(app, "docs", "my-notes.txt")) == "keep" &&
                File.ReadAllText(Directory.GetFiles(Path.Combine(app, "docs"), "USER_GUIDE.html.backup-*")[0]) == "personal changes", "guide updated while preserving user files and edits");
            AppUpdater.CleanupOwnedUpdateBinaries(app, oldExecutables[0]);
            Assert(File.Exists(oldExecutables[0]), "running backup is not deleted");
            AppUpdater.CleanupOwnedUpdateBinaries(app, exe);
            Assert(!File.Exists(oldExecutables[0]) && File.ReadAllText(Path.Combine(app, "ClipToolset-update.exe")) == "user file" &&
                File.ReadAllText(unrelated) == "unrelated executable", "owned update cleaned without touching unmarked files");
            AppUpdater.ApplyPortableFiles(extracted, exe);
            Assert(Directory.GetFiles(app, "README.md.backup-*").Length == 1 && Directory.GetFiles(app, "LICENSE.txt.backup-*").Length == 1, "unchanged documents do not create extra backups");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(root, true);
            }
        }
    }

    static void TestPortableDocumentSync()
    {
        string root = Path.Combine(Path.GetTempPath(), "ClipToolset-docs-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            string readme = Path.Combine(root, "README.md"), license = Path.Combine(root, "LICENSE.txt");
            File.WriteAllText(readme, "personal notes");
            using (var store = new HistoryStore(Path.Combine(root, "data")))
            {
                AppUpdater.SyncPortableDocuments(root, store, "1.2.6");
                Assert(File.ReadAllText(readme).Contains("ClipToolset") && File.ReadAllText(license).Contains("Киселев Никита Евгеньевич"), "portable documents restored from embedded resources");
                Assert(File.ReadAllText(Path.Combine(root, "docs", "USER_GUIDE.html")).Contains("images/history-example.png") &&
                    File.Exists(Path.Combine(root, "docs", "images", "history-example.png")), "portable offline guide and image restored from embedded resources");
                string[] backups = Directory.GetFiles(root, "README.md.backup-*");
                Assert(backups.Length == 1 && File.ReadAllText(backups[0]) == "personal notes", "document synchronization preserves existing file");
                File.WriteAllText(readme, "edited after update");
                AppUpdater.SyncPortableDocuments(root, store, "1.2.6");
                Assert(File.ReadAllText(readme) == "edited after update" && Directory.GetFiles(root, "README.md.backup-*").Length == 1, "same version does not overwrite later edits");
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    static void TestIconsAndThemes()
    {
        string[] allIcons = {
            "arrow", "blur", "close", "copy", "crop", "delete", "emoji", "eraser",
            "eye", "favorite", "highlight", "history", "lock", "more", "ocr", "pen",
            "pin", "print", "rectangle", "redo", "region", "save", "screen", "search",
            "select", "settings", "step", "text", "timer", "undo", "window"
        };
        UiTheme.SetMode("light");
        Assert(!UiTheme.IsDark, "Light mode should not be dark");
        foreach (string name in allIcons)
        {
            Bitmap icon24 = UiIcons.Get(name, 24);
            Bitmap icon36 = UiIcons.GetForDpi(name, 20, 144);
            Assert(icon24 != null && icon24.Width == 24 && icon24.Height == 24, "24px icon " + name);
            Assert(icon36 != null && icon36.Width == 30 && icon36.Height == 30, "150% DPI icon " + name);
        }

        UiTheme.SetMode("dark");
        Assert(UiTheme.IsDark || SystemInformation.HighContrast, "Dark mode active");
        Bitmap darkIcon = UiIcons.Get("settings", 24);
        Assert(darkIcon != null && darkIcon.Width == 24, "Dark mode icon rendered");
        using (Bitmap swatch = UiIcons.Swatch(Color.Red, 18))
            Assert(swatch.Width == 18 && swatch.Height == 18, "Color swatch rendered");
        UiTheme.SetMode("system");
    }

    static void TestShortcuts()
    {
        uint mod, vk;
        string err;
        Assert(HistoryShortcut.TryParse("Alt+V", out mod, out vk, out err) && mod == 1 && vk == 'V', "Alt+V parse");
        Assert(HistoryShortcut.TryParse("PrintScreen", out mod, out vk, out err) && mod == 0 && vk == 0x2C, "Bare PrintScreen parse");
        Assert(HistoryShortcut.TryParse("Shift+PrintScreen", out mod, out vk, out err) && mod == 4 && vk == 0x2C, "Shift+PrintScreen parse");
        Assert(HistoryShortcut.TryParse("F12", out mod, out vk, out err) && mod == 0 && vk == 0x7B, "Bare F12 parse");
        Assert(!HistoryShortcut.TryParse("V", out mod, out vk, out err), "Bare letter must be rejected");

        string splitMod, splitKey;
        HistoryShortcut.Split("PrintScreen", out splitMod, out splitKey);
        Assert(splitMod == "Без модификатора" && splitKey == "PrintScreen", "Split bare PrintScreen");
        Assert(HistoryShortcut.Format(splitMod, splitKey) == "PrintScreen", "Format bare PrintScreen");
    }

    static void TestEmojiCatalog()
    {
        var all = Emoji.Search("");
        Assert(all.Count >= 50, "Expanded emoji catalog loaded");
        var check = Emoji.Search("галочка");
        Assert(check.Count > 0 && check[0].Symbol == "✅", "Russian emoji search");

        string recents = Emoji.RecordRecent("", "🔥");
        recents = Emoji.RecordRecent(recents, "🚀");
        var ordered = Emoji.Search("", recents);
        Assert(ordered[0].Symbol == "🚀" && ordered[1].Symbol == "🔥", "Recent emojis promoted to top");
    }

    static void TestMarkupToolsAndHandles()
    {
        var bmp = new Bitmap(160, 120);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            g.FillRectangle(Brushes.Black, 10, 10, 40, 40);
        }
        using (var doc = new Markup(bmp))
        {
            // Step numbering & smart decrement on Erase
            var s1 = new Mark { Tool = MarkTool.Step, Color = Color.Red };
            s1.Points.Add(new Point(20, 20));
            doc.Add(s1);
            Assert(s1.Number == 1 && doc.NextStep == 2, "First step is 1");

            var s2 = new Mark { Tool = MarkTool.Step, Color = Color.Yellow };
            s2.Points.Add(new Point(60, 20));
            doc.Add(s2);
            Assert(s2.Number == 2 && doc.NextStep == 3, "Second step is 2");

            doc.Erase(new Point(60, 20));
            Assert(doc.NextStep == 2, "Erasing last step resets NextStep to 2");

            // Select & Move with Undo/Redo
            Mark hit = doc.HitTest(new Point(20, 20));
            Assert(hit == s1, "HitTest found step 1");
            doc.Move(s1, 15, 10);
            Assert(s1.Points[0] == new Point(35, 30), "Mark moved");
            doc.Undo();
            Assert(s1.Points[0] == new Point(20, 20), "Mark move undone");
            doc.Redo();
            Assert(s1.Points[0] == new Point(35, 30), "Mark move redone");

            // Arrow endpoint handles & Reshape Undo/Redo
            var arrow = new Mark { Tool = MarkTool.Arrow, Color = Color.Blue, Width = 4 };
            arrow.Points.Add(new Point(10, 80));
            arrow.Points.Add(new Point(90, 80));
            doc.Add(arrow);
            Assert(arrow.GetHandles().Length == 2, "Arrow exposes 2 handles");
            Assert(arrow.HitHandle(new Point(91, 81), 6) == 1, "Hit arrow tip handle");
            Point[] beforeArrow = arrow.Points.ToArray();
            arrow.ApplyHandleDrag(1, beforeArrow, new Point(120, 95), false);
            Point[] afterArrow = arrow.Points.ToArray();
            doc.Reshape(arrow, beforeArrow, afterArrow);
            Assert(arrow.Points[1] == new Point(120, 95), "Arrow reshaped");
            doc.Undo();
            Assert(arrow.Points[1] == new Point(90, 80), "Arrow reshape undone");

            // Frame corner handles with Shift square constraint
            var frame = new Mark { Tool = MarkTool.Frame, Color = Color.Green, Width = 2 };
            frame.Points.Add(new Point(20, 20));
            frame.Points.Add(new Point(60, 50));
            doc.Add(frame);
            Assert(frame.GetHandles().Length == 4, "Frame exposes 4 corner handles");
            Point[] beforeFrame = frame.Points.ToArray();
            frame.ApplyHandleDrag(2, beforeFrame, new Point(70, 90), true);
            Assert(frame.Bounds.Width == frame.Bounds.Height && frame.Bounds.Width == 50, "Shift-dragged frame corner constrained to square");

            // Text annotation with TextBackground & UpdateText Undo/Redo
            var textMark = new Mark {
                Tool = MarkTool.Text, Color = Color.Red, FontSize = 20,
                TextBackground = true, Text = "Ошибка 500"
            };
            textMark.Points.Add(new Point(30, 60));
            doc.Add(textMark);
            doc.UpdateText(textMark, "Исправлено");
            Assert(textMark.Text == "Исправлено", "Text mark updated");
            doc.Undo();
            Assert(textMark.Text == "Ошибка 500", "Text edit undone");

            // Blur / Pixelate rendering
            var blur = new Mark { Tool = MarkTool.Blur, Width = 4 };
            blur.Points.Add(new Point(5, 5));
            blur.Points.Add(new Point(55, 55));
            doc.Add(blur);
            Assert(doc.HitTest(new Point(30, 30)) == blur, "Blur mark hit inside bounds");

            using (Bitmap rendered = doc.Render())
            {
                Assert(rendered.Width == 160 && rendered.Height == 120, "Rendered full dimensions");
                Color edgePixel = rendered.GetPixel(10, 10);
                Assert(edgePixel.R > 0 && edgePixel.R < 255, "Pixelate blended high-contrast boundary");
            }

            // Crop + Undo
            doc.Crop(new Rectangle(10, 10, 50, 40));
            Assert(doc.View == new Rectangle(10, 10, 50, 40), "Cropped view");
            doc.Undo();
            Assert(doc.View == new Rectangle(0, 0, 160, 120), "Crop undone");
        }
    }

    static void TestHistoryStoreFiltersAndMigration()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ClipToolset-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            byte[] samplePng;
            using (var img = new Bitmap(320, 180))
            {
                using (var g = Graphics.FromImage(img)) g.Clear(Color.CornflowerBlue);
                var tmpClip = new ClipContent();
                tmpClip.SetImage(img);
                samplePng = tmpClip.Png;
            }

            int parsedW, parsedH;
            Assert(HistoryStore.TryReadPngDimensions(samplePng, out parsedW, out parsedH) &&
                parsedW == 320 && parsedH == 180, "PNG IHDR parser reads exact width and height");

            using (var store = new HistoryStore(tempDir))
            {
                store.Remember(new ClipContent { Text = "Обычная строка", Html = "<b>Обычная строка</b>" });
                store.Remember(new ClipContent { Text = "SecretPass123!", LocalOnly = true });
                store.Remember(new ClipContent { Text = @"C:\temp\a.txt", ImageKey = "files" });

                var imgClip = new ClipContent();
                using (var img = ClipContent.Decode(samplePng)) imgClip.SetImage(img);
                store.Remember(imgClip);

                string imagesPath = Path.Combine(tempDir, "images");
                Assert(Directory.Exists(imagesPath) && Directory.GetFiles(imagesPath, "*.png").Length == 1,
                    "Image stored externally in data/images/");

                // ContentType filtering
                Assert(store.Recent(false, null, false, 50, HistoryStore.ContentFilter.All).Count == 4, "Filter All = 4");
                Assert(store.Recent(false, null, false, 50, HistoryStore.ContentFilter.ImagesOnly).Count == 1, "Filter ImagesOnly = 1");
                Assert(store.Recent(false, null, false, 50, HistoryStore.ContentFilter.FilesOnly).Count == 1, "Filter FilesOnly = 1");
                Assert(store.Recent(false, null, false, 50, HistoryStore.ContentFilter.TextOnly).Count == 2, "Filter TextOnly = 2");

                // Cyrillic case-insensitive search
                var found = store.Recent(false, "ОБЫЧНАЯ", false, 50);
                Assert(found.Count == 1 && found[0].Content == "Обычная строка", "Cyrillic case-insensitive search works");

                // Save favorite template
                store.SaveFavorite(null, "Добрый день! Спасибо за обращение.", "Приветствие");
                var favs = store.Recent(false, null, true, 50);
                Assert(favs.Count == 1 && favs[0].Pinned && favs[0].Title == "Приветствие", "Favorite saved");

                // ClearHistory keeps favorite & prunes orphan external PNG files
                store.ClearHistory();
                Assert(Directory.GetFiles(imagesPath, "*.png").Length == 0, "Orphan image files pruned on ClearHistory");
            }

            // Inject a legacy inline PNG BLOB directly into SQLite (simulating v1.0.12 database)
            string dbFile = Path.Combine(tempDir, "history.sqlite");
            IntPtr rawDb;
            Assert(sqlite3_open16(dbFile, out rawDb) == 0, "Raw SQLite open");
            try
            {
                IntPtr stmt;
                sqlite3_prepare16_v2(rawDb,
                    "INSERT INTO clips(content,image_key,png,used,position) VALUES('','legacykey',?,strftime('%s','now'),999)",
                    -1, out stmt, IntPtr.Zero);
                sqlite3_bind_blob(stmt, 1, samplePng, samplePng.Length, new IntPtr(-1));
                Assert(sqlite3_step(stmt) == 101, "Inserted legacy inline PNG BLOB");
                sqlite3_finalize(stmt);
            }
            finally { sqlite3_close(rawDb); }

            // Reopen HistoryStore: constructor automatically migrates inline BLOB to data/images/ and extracts dimensions!
            using (var reopened = new HistoryStore(tempDir))
            {
                var imgs = reopened.Recent(false, null, false, 50, HistoryStore.ContentFilter.ImagesOnly);
                Assert(imgs.Count == 1 && imgs[0].ImageWidth == 320 && imgs[0].ImageHeight == 180,
                    "Legacy BLOB migrated to disk with IHDR dimensions extracted");
                var loaded = reopened.Load(imgs[0].Id);
                Assert(loaded.Png != null && loaded.Png.Length == samplePng.Length,
                    "Migrated legacy image loads intact from data/images/");
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    static void TestAutomaticCompaction()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ClipToolset-compact-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var store = new HistoryStore(dir))
            {
                Assert(!store.CompactIfNeeded(), "small database is not compacted");
                store.SaveFavorite(null, "Keep this", "Favorite");
                store.Remember(new ClipContent { Text = new string('x', 2 * 1024 * 1024) });
                var entry = store.Recent(false, null, false, 10).Find(item => !item.Pinned);
                Assert(entry != null, "large history entry saved");
                store.Remove(entry.Id);
                store.SetSetting("compact_last_check", DateTime.UtcNow.Ticks.ToString());
                store.CheckScheduledCompaction();
                Assert(store.CompactIfNeeded(), "daily schedule skips a recent check");
                store.Remember(new ClipContent { Text = new string('y', 2 * 1024 * 1024) });
                entry = store.Recent(false, null, false, 10).Find(item => !item.Pinned);
                store.Remove(entry.Id);
                store.SetSetting("compact_last_check", DateTime.UtcNow.AddDays(-2).Ticks.ToString());
                store.CheckScheduledCompaction();
                Assert(store.Recent(false, null, true, 10).Count == 1, "favorite survives compaction");
                Assert(!store.CompactIfNeeded(), "scheduled compaction reclaimed unused pages");
                long lastCheck;
                Assert(long.TryParse(store.Setting("compact_last_check", "0"), out lastCheck) &&
                    lastCheck > DateTime.UtcNow.AddMinutes(-1).Ticks, "scheduled check time is saved");
            }
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    static void TestOcrHelpers()
    {
        int corrected;
        string norm = WindowsErrorCodes.Normalize("Ошибка 0х8007000Е при запуске", out corrected);
        Assert(corrected == 1 && norm.Contains("0x8007000E"), "Cyrillic lookalikes normalized in 0x error code");

        // Short & 64-bit hex + GUID
        string hexAndGuid = WindowsErrorCodes.Normalize(
            "Адрес 0x00007FF81A2BОООО, код 0xО, id 6dc393e7-6beО-4495-a686-c2554cc6a9f5", out corrected);
        Assert(hexAndGuid == "Адрес 0x00007FF81A2B0000, код 0x0, id 6dc393e7-6be0-4495-a686-c2554cc6a9f5",
            "Hex and GUID normalized: " + hexAndGuid);

        // Numbers, dates, times, IPs, ports, versions, money, units, indexers, comparisons
        string rich = WindowsErrorCodes.Normalize(
            "Дата О5.12.2О26 О7:51:О9 (ОО:ОО), IP 192.168.О.1:8О8О, v1.2.О, порт 4О4, ISO9ОО1, " +
            "договор № ОО42 на 15 ООО,ОО ₽, скидка О%, размер О МБ, доля О,25, arr[О], rc = О;", out corrected);
        string expectedRich =
            "Дата 05.12.2026 07:51:09 (00:00), IP 192.168.0.1:8080, v1.2.0, порт 404, ISO9001, " +
            "договор № 0042 на 15 000,00 ₽, скидка 0%, размер 0 МБ, доля 0,25, arr[0], rc = 0;";
        Assert(rich == expectedRich, "Rich numeric normalization failed. Got: " + rich);

        // Negative tests: normal Russian & English words, abbreviations, and chemical formulas must stay untouched!
        string prose = "ООО «Ромашка» и ОАО «Север» подготовили отчёт о работе — о проекте 15 ООО подали заявки. " +
            "Охрана, охота, без охов и охав. Химия: H2O, CO2, O2 и O3.";
        string untouched = WindowsErrorCodes.Normalize(prose, out corrected);
        Assert(corrected == 0 && untouched == prose, "Prose false positive detected: " + untouched);

        // Manual selection helper
        int replacedChars;
        Assert(WindowsErrorCodes.ReplaceAllZeroLookalikes("SN-ОА-oO", out replacedChars) == "SN-0А-00" && replacedChars == 3,
            "Manual O->0 selection helper");

        // Legacy OCR text inside HistoryEntry matches clean zero query
        var legacyEntry = new HistoryEntry("1", "", null, true, false, "Ошибка сокета 1ОО54 при подключении");
        Assert(legacyEntry.Matches("10054") && legacyEntry.MatchedOnlyByOcr("10054"),
            "HistoryEntry normalizes legacy OCR text for search");

        // Backdrop estimation for dark vs light crops
        using (var darkCrop = new Bitmap(24, 24))
        {
            using (var g = Graphics.FromImage(darkCrop)) g.Clear(Color.FromArgb(30, 30, 30));
            Color darkBg = Recognition.EstimateBackdropGray(darkCrop);
            Assert(darkBg.R < 50 && darkBg.R == darkBg.G && darkBg.G == darkBg.B, "Dark crop backdrop estimated");
        }

        var versions = new OcrResultVersions();
        versions.Add(new OcrResultVersions.Result("Первый", "WinOCR", 0), "", 0, 0);
        versions.Add(new OcrResultVersions.Result("Второй", "Tesseract", 0), "Первый (правка)", 2, 3);
        Assert(versions.HasAlternative, "OCR alternative version available");
        var prev = versions.Switch("Второй", 0, 0);
        Assert(prev.Text == "Первый (правка)" && prev.SelectionStart == 2, "Edited previous OCR text preserved");
    }

    static void TestPlacementAndZoom()
    {
        var fitted = PanelPlacement.Fit(new Point(1900, 1050), new Rectangle(0, 0, 1920, 1080), new Size(380, 460));
        Assert(fitted.Right <= 1920 && fitted.Bottom <= 1080, "Panel fitted inside monitor working area");

        var fitImg = ImageZoom.FitSize(new Size(2000, 1000), new Size(1000, 800));
        Assert(fitImg == new Size(1000, 500), "Aspect-preserving FitSize");
    }

    static void TestUiFormsConstruction()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ClipToolset-ui-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var store = new HistoryStore(tempDir))
            {
                var clip = new ClipContent();
                using (var bmp = new Bitmap(240, 160))
                {
                    using (var g = Graphics.FromImage(bmp)) g.Clear(Color.LightSteelBlue);
                    clip.SetImage(bmp);
                }
                using (var editor = new MarkupEditor(clip.Png, store, null, null, null, true))
                {
                    var h = editor.Handle;
                    Assert(h != IntPtr.Zero, "MarkupEditor handle created");
                }
                var values = new SettingsValues {
                    RetentionDays = 30,
                    PasswordTtlMinutes = 15,
                    ThemeMode = "dark",
                    SingleClickPaste = true,
                    MaskPasswords = true,
                    Shortcuts = new[] { "Alt+V", "PrintScreen" },
                    TesseractPath = ""
                };
                using (var settings = new SettingsWindow(values, null, "Проверка уведомления", delegate { return null; }))
                {
                    var sh = settings.Handle;
                    Assert(sh != IntPtr.Zero, "SettingsWindow handle created");
                    var versionLabel = FindAccessible(settings, "Текущая версия");
                    Assert(versionLabel != null && versionLabel.Text.Contains(AppUpdater.FormatShortVersion(AppUpdater.CurrentVersion())),
                        "settings show current version");
                    var apply = (Control)settings.AcceptButton;
                    var cancel = (Control)settings.CancelButton;
                    apply.Parent.PerformLayout();
                    Assert(apply.Top == cancel.Top && apply.Height == cancel.Height, "settings footer buttons aligned");
                    var theme = (ComboBox)FindAccessible(settings, "Тема интерфейса");
                    var ttl = (ComboBox)FindAccessible(settings, "Автоудаление паролей");
                    theme.Parent.PerformLayout();
                    ttl.Parent.PerformLayout();
                    Assert(theme.Bottom <= theme.Parent.ClientSize.Height && ttl.Bottom <= ttl.Parent.ClientSize.Height,
                        "settings dropdowns fit inside their rows");
                    settings.ResetToDefaults();
                    Assert(theme.SelectedIndex == 0 && ttl.SelectedIndex == 0,
                        "reset restores default dropdown selections");
                    var shortcut = (ComboBox)FindAccessible(settings, "Открыть историю, модификаторы");
                    var key = (ComboBox)FindAccessible(settings, "Открыть историю, клавиша");
                    Assert(shortcut != null && key != null, "shortcut settings are present");
                    var modifierHandle = shortcut.Handle;
                    var keyHandle = key.Handle;
                    string modifierBefore = shortcut.Text, keyBefore = key.Text;
                    SendMessage(modifierHandle, 0x020A, new IntPtr(120 << 16), IntPtr.Zero);
                    SendMessage(keyHandle, 0x020A, new IntPtr(120 << 16), IntPtr.Zero);
                    Assert(shortcut.Text == modifierBefore && key.Text == keyBefore, "mouse wheel does not change closed shortcut lists");
                    var days = (NumericUpDown)FindAccessible(settings, "Срок хранения, дней");
                    Assert(days.Value == 30, "reset restores default retention");
                }
                using (var about = new AboutWindow())
                {
                    var license = (TextBox)FindAccessible(about, "Текст лицензии");
                    Assert(license != null && license.ReadOnly && license.Text.Contains("Киселев Никита Евгеньевич") &&
                        license.Text.Contains("Сторонние компоненты"), "about window displays complete embedded license and author");
                }
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    static Control FindAccessible(Control root, string name)
    {
        if (root.AccessibleName == name) return root;
        foreach (Control child in root.Controls)
        {
            Control result = FindAccessible(child, name);
            if (result != null) return result;
        }
        return null;
    }
}
