using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

internal sealed class HistoryStore : IDisposable
{
    const string Library = "winsqlite3.dll";
    [DllImport(Library, CharSet = CharSet.Unicode)] static extern int sqlite3_open16(string path, out IntPtr db);
    [DllImport(Library)] static extern int sqlite3_close(IntPtr db);
    [DllImport(Library, CharSet = CharSet.Unicode)] static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int bytes, out IntPtr statement, IntPtr tail);
    [DllImport(Library, CharSet = CharSet.Unicode)] static extern int sqlite3_bind_text16(IntPtr statement, int index, string value, int bytes, IntPtr destructor);
    [DllImport(Library)] static extern int sqlite3_step(IntPtr statement);
    [DllImport(Library)] static extern int sqlite3_finalize(IntPtr statement);
    [DllImport(Library)] static extern IntPtr sqlite3_column_text16(IntPtr statement, int index);
    [DllImport(Library)] static extern int sqlite3_column_bytes16(IntPtr statement, int index);
    [DllImport(Library)] static extern IntPtr sqlite3_errmsg16(IntPtr db);
    [DllImport(Library)] static extern int sqlite3_column_count(IntPtr statement);
    [DllImport(Library)] static extern int sqlite3_bind_blob(IntPtr statement, int index, byte[] value, int bytes, IntPtr destructor);
    [DllImport(Library)] static extern int sqlite3_bind_null(IntPtr statement, int index);
    [DllImport(Library)] static extern int sqlite3_column_type(IntPtr statement, int index);
    [DllImport(Library)] static extern IntPtr sqlite3_column_blob(IntPtr statement, int index);
    [DllImport(Library)] static extern int sqlite3_column_bytes(IntPtr statement, int index);
    [DllImport(Library)] static extern int sqlite3_changes(IntPtr db);

    IntPtr db;
    readonly string imagesDir;

    public HistoryStore(string directory)
    {
        Directory.CreateDirectory(directory);
        imagesDir = Path.Combine(directory, "images");
        try
        {
            Check(sqlite3_open16(Path.Combine(directory, "history.sqlite"), out db));
            Query("PRAGMA journal_mode=WAL");
            Query("PRAGMA synchronous=NORMAL");
            Query("PRAGMA busy_timeout=3000");
            Query("CREATE TABLE IF NOT EXISTS settings (name TEXT PRIMARY KEY, value TEXT NOT NULL)");
            Transaction(delegate {
                Query(@"CREATE TABLE IF NOT EXISTS clips (
                    id INTEGER PRIMARY KEY, content TEXT NOT NULL, image_key TEXT NOT NULL DEFAULT '',
                    html TEXT NOT NULL DEFAULT '', rtf TEXT NOT NULL DEFAULT '', png BLOB, thumbnail BLOB,
                    title TEXT, used INTEGER NOT NULL, position INTEGER NOT NULL, UNIQUE(content,image_key))");
                var columns = Query("PRAGMA table_info(clips)");
                EnsureColumn(columns, "local_only", "INTEGER NOT NULL DEFAULT 0");
                EnsureColumn(columns, "ocr_text", "TEXT");
                EnsureColumn(columns, "image_width", "INTEGER NOT NULL DEFAULT 0");
                EnsureColumn(columns, "image_height", "INTEGER NOT NULL DEFAULT 0");
                EnsureColumn(columns, "format_flags", "INTEGER NOT NULL DEFAULT 0");
                EnsureColumn(columns, "image_file", "TEXT");
                if (Query("SELECT 1 FROM sqlite_master WHERE type='table' AND name='text_history'").Count > 0)
                {
                    Query("CREATE TABLE IF NOT EXISTS favorites (content TEXT PRIMARY KEY NOT NULL, title TEXT NOT NULL)");
                    Query(@"INSERT INTO clips(content,title,used,position)
                        SELECT h.content,f.title,h.used,h.id FROM text_history h LEFT JOIN favorites f ON h.content=f.content");
                    Query("DROP TABLE text_history");
                    Query("DROP TABLE favorites");
                }
                if (Setting("migrated_format_flags", "0") != "1")
                {
                    Query(@"UPDATE clips SET format_flags =
                        (CASE WHEN length(html) > 0 THEN 1 ELSE 0 END) |
                        (CASE WHEN length(rtf) > 0 THEN 2 ELSE 0 END)
                        WHERE format_flags = 0 AND (length(html) > 0 OR length(rtf) > 0)");
                    SetSetting("migrated_format_flags", "1");
                }
            });
            Query("CREATE INDEX IF NOT EXISTS clips_position ON clips(position)");
            Query("CREATE INDEX IF NOT EXISTS clips_expiry ON clips(used) WHERE title IS NULL");
            Expire();
            MigrateInlineImagesBatch(16);
        }
        catch { Dispose(); throw; }
    }

    void EnsureColumn(List<object[]> columns, string name, string definition)
    {
        if (!columns.Any(column => (string)column[1] == name))
            Query("ALTER TABLE clips ADD COLUMN " + name + " " + definition);
    }

    internal static bool TryReadPngDimensions(byte[] png, out int width, out int height)
    {
        width = height = 0;
        if (png == null || png.Length < 24) return false;
        // PNG signature: 89 50 4E 47 0D 0A 1A 0A, followed by 4-byte length and "IHDR"
        if (png[0] != 0x89 || png[1] != 0x50 || png[2] != 0x4E || png[3] != 0x47 ||
            png[12] != (byte)'I' || png[13] != (byte)'H' || png[14] != (byte)'D' || png[15] != (byte)'R')
            return false;
        width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        return width > 0 && height > 0;
    }

    /// <summary>
    /// Gradually moves legacy inline PNG BLOBs out of history.sqlite into data/images/*.png
    /// and compacts the database once the final inline BLOB is externalized.
    /// </summary>
    internal int MigrateInlineImagesBatch(int maxCount = 25)
    {
        if (maxCount <= 0) return 0;
        var rows = Query("SELECT id, png FROM clips WHERE png IS NOT NULL LIMIT " + maxCount);
        if (rows.Count == 0) return 0;
        int migrated = 0;
        Transaction(delegate {
            foreach (var row in rows)
            {
                string id = (string)row[0];
                byte[] png = row[1] as byte[];
                if (png == null || png.Length == 0)
                {
                    Query("UPDATE clips SET png=NULL WHERE id=?", id);
                    continue;
                }
                string fileName = StoreImageOnDisk(png);
                int w, h;
                TryReadPngDimensions(png, out w, out h);
                Query("UPDATE clips SET png=NULL, image_file=?, image_width=CASE WHEN image_width>0 THEN image_width ELSE ? END, image_height=CASE WHEN image_height>0 THEN image_height ELSE ? END WHERE id=?",
                    fileName, w.ToString(), h.ToString(), id);
                migrated++;
            }
        });
        if (migrated > 0 && Query("SELECT 1 FROM clips WHERE png IS NOT NULL LIMIT 1").Count == 0)
        {
            TryCompact();
        }
        return migrated;
    }

    public string Setting(string name, string fallback)
    {
        var rows = Query("SELECT value FROM settings WHERE name=?", name);
        return rows.Count == 0 ? fallback : (string)rows[0][0];
    }

    public void SetSetting(string name, string value)
    {
        Query("INSERT OR REPLACE INTO settings(name,value) VALUES (?,?)", name, value);
    }

    const string NextPosition = "(SELECT COALESCE(MAX(position),0)+1 FROM clips)";

    public int RetentionDays
    {
        get
        {
            int days;
            return int.TryParse(Setting("history_days", "30"), out days) && days > 0 && days <= 36500 ? days : 30;
        }
    }

    public int PasswordTtlMinutes
    {
        get
        {
            int minutes;
            return int.TryParse(Setting("password_ttl_minutes", "0"), out minutes) && minutes >= 0 && minutes <= 525600 ? minutes : 0;
        }
    }

    internal void SaveSettings(SettingsValues values, Action updateStartup)
    {
        if (values.RetentionDays < 1 || values.RetentionDays > 36500)
            throw new ArgumentOutOfRangeException("values");
        Transaction(delegate {
            SetSetting("history_days", values.RetentionDays.ToString());
            SetSetting("start_hidden", values.StartHidden ? "1" : "0");
            SetSetting("panel_anchor", values.AtCaret ? "caret" : "mouse");
            SetSetting("single_click_paste", values.SingleClickPaste ? "1" : "0");
            SetSetting("theme_mode", values.ThemeMode ?? "system");
            SetSetting("mask_passwords", values.MaskPasswords ? "1" : "0");
            SetSetting("ignore_passwords", values.IgnorePasswords ? "1" : "0");
            SetSetting("password_ttl_minutes", Math.Max(0, values.PasswordTtlMinutes).ToString());
            SetSetting("capture_quick_copy", values.QuickCopy ? "1" : "0");
            SetSetting("background_ocr", values.BackgroundOcr ? "1" : "0");
            SetSetting("auto_update_check", values.AutoUpdateCheck ? "1" : "0");
            SetSetting("tesseract_path", values.TesseractPath ?? "");
            SetSetting("history_shortcut", values.Shortcuts[0]);
            SetSetting("capture_shortcut", values.Shortcuts[1]);
            Expire();
            if (updateStartup != null) updateStartup();
        });
    }

    public int Expire()
    {
        Query("DELETE FROM clips WHERE title IS NULL AND used < CAST(strftime('%s','now',?) AS INTEGER)",
            "-" + RetentionDays + " days");
        int removed = sqlite3_changes(db);
        int pwdMinutes = PasswordTtlMinutes;
        if (pwdMinutes > 0)
        {
            Query("DELETE FROM clips WHERE title IS NULL AND local_only=1 AND used < CAST(strftime('%s','now',?) AS INTEGER)",
                "-" + pwdMinutes + " minutes");
            removed += sqlite3_changes(db);
        }
        if (removed > 0) PruneOrphanImages();
        return removed;
    }

    string StoreImageOnDisk(byte[] png)
    {
        if (png == null || png.Length == 0) return null;
        Directory.CreateDirectory(imagesDir);
        string fileName;
        using (var sha = SHA256.Create())
            fileName = BitConverter.ToString(sha.ComputeHash(png)).Replace("-", "").ToLowerInvariant() + ".png";
        string fullPath = Path.Combine(imagesDir, fileName);
        if (!File.Exists(fullPath))
        {
            string temp = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllBytes(temp, png);
            try
            {
                if (!File.Exists(fullPath)) File.Move(temp, fullPath);
            }
            catch (IOException) { }
            finally
            {
                if (File.Exists(temp)) { try { File.Delete(temp); } catch { } }
            }
        }
        return fileName;
    }

    byte[] ReadImageBytes(byte[] inlinePng, string imageFile)
    {
        if (inlinePng != null && inlinePng.Length > 0) return inlinePng;
        if (string.IsNullOrEmpty(imageFile)) return null;
        string path = Path.Combine(imagesDir, Path.GetFileName(imageFile));
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    void PruneOrphanImages()
    {
        if (!Directory.Exists(imagesDir)) return;
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Query("SELECT image_file FROM clips WHERE image_file IS NOT NULL"))
        {
            string file = row[0] as string;
            if (!string.IsNullOrEmpty(file)) active.Add(Path.GetFileName(file));
        }
        try
        {
            foreach (string file in Directory.GetFiles(imagesDir, "*.png"))
                if (!active.Contains(Path.GetFileName(file)))
                    try { File.Delete(file); } catch { }
        }
        catch { }
    }

    public void Remember(ClipContent clip)
    {
        string imageFile = StoreImageOnDisk(clip.Png);
        int w = clip.ImageWidth, h = clip.ImageHeight;
        if ((w <= 0 || h <= 0) && clip.Png != null) TryReadPngDimensions(clip.Png, out w, out h);
        string flags = clip.FormatFlags.ToString();
        string width = w.ToString();
        string height = h.ToString();
        Transaction(delegate {
            var rows = Query("SELECT id FROM clips WHERE content=? AND image_key=?", clip.Text, clip.ImageKey);
            if (rows.Count == 0)
                Query(@"INSERT INTO clips(content,image_key,html,rtf,png,image_file,thumbnail,local_only,image_width,image_height,format_flags,used,position)
                        VALUES(?,?,?,?,NULL,?,?,?,?,?,?,strftime('%s','now')," + NextPosition + ")",
                    clip.Text, clip.ImageKey, (object)clip.NativeHtml ?? clip.Html, (object)clip.NativeRtf ?? clip.Rtf,
                    imageFile, clip.Thumbnail, clip.LocalOnly ? "1" : "0", width, height, flags);
            else
            {
                string id = (string)rows[0][0];
                if (imageFile != null)
                    Query("UPDATE clips SET html=?,rtf=?,local_only=?,png=NULL,image_file=?,thumbnail=?,image_width=?,image_height=?,format_flags=? WHERE id=?",
                        (object)clip.NativeHtml ?? clip.Html, (object)clip.NativeRtf ?? clip.Rtf, clip.LocalOnly ? "1" : "0",
                        imageFile, clip.Thumbnail, width, height, flags, id);
                else
                    Query("UPDATE clips SET html=?,rtf=?,local_only=?,format_flags=? WHERE id=?",
                        (object)clip.NativeHtml ?? clip.Html, (object)clip.NativeRtf ?? clip.Rtf, clip.LocalOnly ? "1" : "0", flags, id);
                Touch(id);
            }
        });
    }

    public void Touch(string id)
    {
        Query("UPDATE clips SET used=strftime('%s','now'), position=" + NextPosition + " WHERE id=?", id);
    }

    internal enum ContentFilter { All = 0, TextOnly = 1, ImagesOnly = 2, FilesOnly = 3 }

    public List<HistoryEntry> Recent(bool includeOcr = false, string search = null, bool favoritesOnly = false,
        int limit = 250, ContentFilter contentFilter = ContentFilter.All)
    {
        if (limit <= 0) limit = 250;
        bool hasSearch = !string.IsNullOrWhiteSpace(search);
        var whereParts = new List<string>();
        if (favoritesOnly) whereParts.Add("title IS NOT NULL");
        if (contentFilter == ContentFilter.ImagesOnly) whereParts.Add("(png IS NOT NULL OR image_file IS NOT NULL)");
        else if (contentFilter == ContentFilter.FilesOnly) whereParts.Add("image_key='files'");
        else if (contentFilter == ContentFilter.TextOnly) whereParts.Add("(png IS NULL AND image_file IS NULL AND image_key!='files')");

        string whereClause = whereParts.Count == 0 ? "" : (" WHERE " + string.Join(" AND ", whereParts.ToArray()));
        string sql = "SELECT id,content,title,(png IS NOT NULL OR image_file IS NOT NULL),image_key='files'," +
            (includeOcr ? "ocr_text" : "NULL") + ",local_only,used,image_width,image_height,format_flags FROM clips" +
            whereClause +
            " ORDER BY position DESC" +
            (hasSearch ? "" : " LIMIT " + limit);

        var entries = new List<HistoryEntry>();
        foreach (var row in Query(sql))
        {
            long used;
            long.TryParse(row[7] as string ?? "0", out used);
            int imgW, imgH, fmt;
            int.TryParse(row[8] as string ?? "0", out imgW);
            int.TryParse(row[9] as string ?? "0", out imgH);
            int.TryParse(row[10] as string ?? "0", out fmt);
            var entry = new HistoryEntry(
                (string)row[0],
                (string)row[1],
                (string)row[2],
                (string)row[3] == "1",
                (string)row[4] == "1",
                (string)row[5],
                (string)row[6] == "1",
                used,
                imgW,
                imgH,
                fmt);
            if (!hasSearch || entry.Matches(search))
            {
                entries.Add(entry);
                if (entries.Count >= limit) break;
            }
        }
        return entries;
    }

    internal object[] NextOcrImage()
    {
        var rows = Query("SELECT id,image_key,png,image_file FROM clips WHERE (png IS NOT NULL OR image_file IS NOT NULL) AND ocr_text IS NULL ORDER BY position DESC LIMIT 1");
        if (rows.Count == 0) return null;
        byte[] png = ReadImageBytes(rows[0][2] as byte[], rows[0][3] as string);
        if (png == null)
        {
            SaveOcrText((string)rows[0][0], (string)rows[0][1], "");
            return null;
        }
        return new object[] { rows[0][0], rows[0][1], png };
    }

    internal void SaveOcrText(string id, string imageKey, string text)
    {
        Query("UPDATE clips SET ocr_text=? WHERE id=? AND image_key=? AND ocr_text IS NULL", text, id, imageKey);
    }

    public byte[] Thumbnail(string id)
    {
        var rows = Query("SELECT thumbnail FROM clips WHERE id=?", id);
        return rows.Count == 0 ? null : (byte[])rows[0][0];
    }

    public ClipContent Load(string id)
    {
        var rows = Query("SELECT content,html,rtf,png,image_key,local_only,image_file,image_width,image_height FROM clips WHERE id=?", id);
        if (rows.Count == 0) throw new IOException("Запись удалена.");
        var row = rows[0];
        int w, h;
        int.TryParse(row[7] as string ?? "0", out w);
        int.TryParse(row[8] as string ?? "0", out h);
        byte[] png = ReadImageBytes(row[3] as byte[], row[6] as string);
        if ((w <= 0 || h <= 0) && png != null) TryReadPngDimensions(png, out w, out h);
        return new ClipContent {
            Text = (string)row[0],
            Html = row[1] as string ?? "",
            Rtf = row[2] as string ?? "",
            NativeHtml = row[1] as byte[],
            NativeRtf = row[2] as byte[],
            Png = png,
            ImageKey = (string)row[4],
            LocalOnly = (string)row[5] == "1",
            ImageWidth = w,
            ImageHeight = h
        };
    }

    public void Unpin(string id) { Query("UPDATE clips SET title=NULL WHERE id=?", id); }

    public void ClearHistory()
    {
        Query("DELETE FROM clips WHERE title IS NULL");
        PruneOrphanImages();
        TryCompact();
    }

    public void Remove(string id)
    {
        Query("DELETE FROM clips WHERE id=?", id);
        PruneOrphanImages();
    }

    public void RemoveConfidential()
    {
        Query("DELETE FROM clips WHERE local_only=1 AND title IS NULL");
    }

    public void TryCompact()
    {
        try
        {
            Query("PRAGMA wal_checkpoint(TRUNCATE)");
            Query("VACUUM");
        }
        catch { }
    }

    internal bool CompactIfNeeded()
    {
        try
        {
            long freePages, totalPages, pageSize;
            if (!long.TryParse((string)Query("PRAGMA freelist_count")[0][0], out freePages) ||
                !long.TryParse((string)Query("PRAGMA page_count")[0][0], out totalPages) ||
                !long.TryParse((string)Query("PRAGMA page_size")[0][0], out pageSize)) return false;
            // Avoid rewriting small databases or reclaiming a negligible amount of space.
            if (freePages * pageSize < 1024 * 1024 || freePages < (totalPages + 3) / 4) return false;
            Query("PRAGMA wal_checkpoint(TRUNCATE)");
            Query("VACUUM");
            Query("PRAGMA wal_checkpoint(TRUNCATE)");
            return true;
        }
        catch { return false; }
    }

    internal void CheckScheduledCompaction()
    {
        try
        {
            long now = DateTime.UtcNow.Ticks, last;
            if (long.TryParse(Setting("compact_last_check", "0"), out last) &&
                last > 0 && last <= now && now - last < TimeSpan.TicksPerDay) return;
            SetSetting("compact_last_check", now.ToString());
            CompactIfNeeded();
        }
        catch { }
    }

    public void SaveFavorite(HistoryEntry original, string content, string title)
    {
        if (original != null && original.Content == content)
        {
            Query("UPDATE clips SET title=? WHERE id=?", title, original.Id);
            return;
        }
        if (string.IsNullOrEmpty(content)) throw new ArgumentException("Введите текст шаблона.");
        Transaction(delegate {
            var existing = Query("SELECT id,title FROM clips WHERE content=? AND image_key=''", content);
            if (existing.Count > 0 && existing[0][1] != null)
                throw new InvalidOperationException("В избранном уже есть запись с таким текстом.");
            if (original != null) Query("DELETE FROM clips WHERE id=?", original.Id);
            if (existing.Count > 0)
            {
                string id = (string)existing[0][0];
                Query("UPDATE clips SET title=? WHERE id=?", title, id);
                Touch(id);
            }
            else Query("INSERT INTO clips(content,title,used,position) VALUES(?,?,strftime('%s','now')," + NextPosition + ")", content, title);
        });
        PruneOrphanImages();
    }

    void Transaction(Action change)
    {
        Query("BEGIN IMMEDIATE");
        try { change(); Query("COMMIT"); }
        catch { Query("ROLLBACK"); throw; }
    }

    void Check(int code)
    {
        if (code != 0) throw new IOException(db == IntPtr.Zero ? "Не удалось открыть базу истории." : Marshal.PtrToStringUni(sqlite3_errmsg16(db)));
    }

    List<object[]> Query(string sql, params object[] values)
    {
        IntPtr statement;
        Check(sqlite3_prepare16_v2(db, sql, -1, out statement, IntPtr.Zero));
        try
        {
            for (int i = 0; i < values.Length; i++)
            {
                var bytes = values[i] as byte[];
                if (values[i] == null) Check(sqlite3_bind_null(statement, i + 1));
                else if (bytes != null) Check(sqlite3_bind_blob(statement, i + 1, bytes, bytes.Length, new IntPtr(-1)));
                else
                {
                    string value = (string)values[i];
                    Check(sqlite3_bind_text16(statement, i + 1, value, checked(value.Length * 2), new IntPtr(-1)));
                }
            }
            var rows = new List<object[]>();
            int code;
            while ((code = sqlite3_step(statement)) == 100)
            {
                var row = new object[sqlite3_column_count(statement)];
                for (int i = 0; i < row.Length; i++)
                {
                    if (sqlite3_column_type(statement, i) == 4)
                    {
                        IntPtr blob = sqlite3_column_blob(statement, i);
                        var bytes = new byte[sqlite3_column_bytes(statement, i)];
                        if (bytes.Length > 0) Marshal.Copy(blob, bytes, 0, bytes.Length);
                        row[i] = bytes;
                        continue;
                    }
                    IntPtr ptr = sqlite3_column_text16(statement, i);
                    if (ptr != IntPtr.Zero) row[i] = Marshal.PtrToStringUni(ptr, sqlite3_column_bytes16(statement, i) / 2);
                }
                rows.Add(row);
            }
            if (code != 101) Check(code);
            return rows;
        }
        finally { sqlite3_finalize(statement); }
    }

    public void Dispose()
    {
        if (db != IntPtr.Zero) sqlite3_close(db);
        db = IntPtr.Zero;
    }
}
