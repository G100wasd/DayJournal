using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace DayJournal.Storage
{
    internal sealed class SearchHit
    {
        public DateTime Date { get; }
        public string Excerpt { get; }
        public string Label => Date.PageLabel();
        public SearchHit(DateTime date, string excerpt) => (Date, Excerpt) = (date, excerpt);
    }

    internal sealed class Notebook : IDisposable
    {
        private readonly FileStream _lease;
        private readonly object _gate = new object();
        private readonly Dictionary<DateTime, string> _files = new Dictionary<DateTime, string>();
        private readonly HashSet<DateTime> _conflicts = new HashSet<DateTime>();
        private readonly List<string> _warnings = new List<string>();
        public readonly string DirectoryPath;
        public readonly string StatePath;
        public readonly string ExportPath;
        public string BackupDirectory => Path.Combine(StatePath, "上一版");
        public string[] Warnings { get { lock (_gate) return _warnings.ToArray(); } }

        public Notebook(string root)
        {
            string fullPath = LocalPath(root);
            DirectoryPath = Path.Combine(fullPath, "日记");
            StatePath = Path.Combine(fullPath, ".local");
            ExportPath = Path.Combine(fullPath, "导出");
            Directory.CreateDirectory(DirectoryPath);
            Directory.CreateDirectory(StatePath);
            try
            {
                _lease = new FileStream(Path.Combine(StatePath, "book.lock"), FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException)
            {
                throw new ArchiveProblem("这个日记本已经打开，或没有写入权限。请检查是否有其他窗口正在使用。");
            }
        }

        public static string LocalPath(string path)
        {
            string full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\", StringComparison.Ordinal) ||
                new DriveInfo(Path.GetPathRoot(full)).DriveType == DriveType.Network)
                throw new ArchiveProblem("只支持本机文件，请先把文件复制到本地。");
            return full;
        }

        public void Dispose() => _lease.Dispose();

        public void Scan()
        {
            var files = new Dictionary<DateTime, string>();
            var conflicts = new HashSet<DateTime>();
            var warnings = new List<string>();
            foreach (string path in Directory.EnumerateFiles(DirectoryPath, "*" + DayArchive.Extension))
            {
                if (!String.Equals(Path.GetExtension(path), DayArchive.Extension, StringComparison.OrdinalIgnoreCase)) continue;
                string name = Path.GetFileName(path);
                try
                {
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        throw new ArchiveProblem("请使用本机文件。");
                    DateTime date = DayArchive.ReadDate(path);
                    if (files.TryGetValue(date, out string other))
                    {
                        conflicts.Add(date);
                        warnings.Add(date.Key() + " 有多份日记（" + other + "、" + name + "），请仅保留一份后刷新。");
                    }
                    else files.Add(date, name);
                }
                catch (Exception ex) when (!(ex is OutOfMemoryException))
                {
                    if (JournalDate.TryKey(Path.GetFileNameWithoutExtension(path), out var day)) conflicts.Add(day);
                    warnings.Add(name + " 无法读取，已保留原件。");
                }
            }
            lock (_gate)
            {
                _files.Clear();
                foreach (var file in files) _files.Add(file.Key, file.Value);
                _conflicts.Clear();
                _conflicts.UnionWith(conflicts);
                _warnings.Clear();
                _warnings.AddRange(warnings);
            }
        }

        public bool Has(DateTime day) { lock (_gate) return _files.ContainsKey(day.Date); }
        public bool Blocked(DateTime day) { lock (_gate) return _conflicts.Contains(day.Date); }
        private void Guard(DateTime date)
        {
            if (Blocked(date)) throw new ArchiveProblem(date.Key() + " 的日记重复或损坏，已暂停写入。请检查日记目录后按 F5 刷新。");
        }

        public Entry Open(DateTime day)
        {
            day = day.Date;
            Guard(day);
            string name;
            lock (_gate) if (!_files.TryGetValue(day, out name)) return new Entry(day);
            var entry = DayArchive.Read(Path.Combine(DirectoryPath, name));
            if (entry.Day != day) throw new ArchiveProblem("日期已在外部改动，请按 F5 刷新。");
            return entry;
        }

        public static string SafeName(string input)
        {
            string stem = input.Trim();
            if (stem.EndsWith(DayArchive.Extension, StringComparison.OrdinalIgnoreCase))
                stem = stem.Substring(0, stem.Length - DayArchive.Extension.Length).TrimEnd();
            if (stem.Length < 1 || stem.Length > 90 || stem.EndsWith(".", StringComparison.Ordinal) ||
                stem.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                Regex.IsMatch(stem, @"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³])\s*(\.|$)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                throw new ArchiveProblem("请填写 1 至 90 个字符的有效文件名，不要包含路径或系统保留名称。");
            return stem + DayArchive.Extension;
        }

        private static string NewTemporaryPath(string folder) => Path.Combine(folder, "." + Guid.NewGuid().ToString("N") + ".tmp");
        private static void RemoveTemp(string path)
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private string Backup(DateTime date) => Path.Combine(BackupDirectory, date.Key() + DayArchive.Extension);
        public bool HasBackup(DateTime date) => File.Exists(Backup(date));

        private static FileStream OpenChecked(string path, Entry entry)
        {
            var original = DayArchive.OpenFile(path, pin:true);
            try
            {
                if (DayArchive.Revision(original) != entry.Revision)
                    throw new ArchiveProblem("文件已在外部改动，已停止覆盖。可先导出副本，再刷新日记本。");
                return original;
            }
            catch { original.Dispose(); throw; }
        }

        // All calls that mutate a notebook run through the window's single save pipeline.
        // The temp file and destination share a volume. Never truncate the previous entry.
        public Entry Save(Entry entry, DateTimeOffset stamp, string? newName = null)
        {
            Guard(entry.Day);
            string name = entry.FileName ?? SafeName(newName ?? entry.Day.Key());
            string target = Path.Combine(DirectoryPath, name);
            string tmp = NewTemporaryPath(DirectoryPath);
            bool replacing = entry.Revision != null;
            lock (_gate)
            {
                if (replacing && (!_files.TryGetValue(entry.Day, out string known) || known != name))
                    throw new ArchiveProblem("这篇日记的位置已经更改，请先刷新。");
                if (!replacing && (_files.ContainsKey(entry.Day) || File.Exists(target)))
                    throw new ArchiveProblem("日记或同名文件已存在，请改用其他文件名或刷新。");
            }

            try
            {
                string revision;
                using (var source = replacing ? OpenChecked(target, entry) : null)
                using (var dest = new FileStream(tmp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536))
                {
                    DayArchive.Write(dest, entry, stamp, source);
                    dest.Flush(true);
                    revision = DayArchive.Revision(dest);
                }

                if (replacing)
                {
                    Directory.CreateDirectory(BackupDirectory);
                    File.Replace(tmp, target, Backup(entry.Day));
                }
                else File.Move(tmp, target);
                lock (_gate) _files[entry.Day] = name;
                return entry.Commit(name, revision, stamp);
            }
            finally { RemoveTemp(tmp); }
        }

        public Entry Rename(Entry entry, string requested)
        {
            Guard(entry.Day);
            string name = SafeName(requested);
            if (entry.FileName == null) throw new ArchiveProblem("请先保存一篇日记。");
            if (entry.FileName == name) return entry;
            string before = Path.Combine(DirectoryPath, entry.FileName);
            string after = Path.Combine(DirectoryPath, name);
            if (!string.Equals(after, before, StringComparison.OrdinalIgnoreCase) && File.Exists(after))
                throw new ArchiveProblem("已经有一篇同名日记。");
            using (OpenChecked(before, entry)) { }
            File.Move(before, after);
            lock (_gate) _files[entry.Day] = name;
            return entry.Relocate(name);
        }

        public byte[] PhotoBytes(Entry entry, Photo photo)
        {
            if (photo.Pending != null) return photo.Pending;
            if (entry.FileName == null) throw new ArchiveProblem("未找到照片。");
            return DayArchive.ReadPhoto(Path.Combine(DirectoryPath, entry.FileName), photo);
        }

        public Entry Restore(Entry current)
        {
            Guard(current.Day);
            if (current.FileName == null) throw new ArchiveProblem("没有可恢复的原件。");
            string backup = Backup(current.Day);
            string target = Path.Combine(DirectoryPath, current.FileName);
            string temp = NewTemporaryPath(DirectoryPath);
            try
            {
                File.Copy(backup, temp, false);
                Entry old = DayArchive.Read(temp);
                if (old.Day != current.Day) throw new ArchiveProblem("备份与日期不一致。");
                DayArchive.VerifyPhotos(temp, old);
                using (OpenChecked(target, current)) { }
                File.Replace(temp, target, backup);
                return old.Relocate(current.FileName);
            }
            finally { RemoveTemp(temp); }
        }

        public Entry Import(string source)
        {
            string path = LocalPath(source);
            if (!string.Equals(Path.GetExtension(path), DayArchive.Extension, StringComparison.OrdinalIgnoreCase))
                throw new ArchiveProblem("请选择 .dayJournal 文件。");
            string filename = SafeName(Path.GetFileName(path));
            string dest = Path.Combine(DirectoryPath, filename);
            if (String.Equals(path, dest, StringComparison.OrdinalIgnoreCase))
            {
                Scan();
                return Open(DayArchive.ReadDate(path));
            }
            string tmp = NewTemporaryPath(DirectoryPath);
            try
            {
                using (var file = DayArchive.OpenFile(path))
                using (var copy = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    file.CopyTo(copy);
                var imported = DayArchive.Read(tmp);
                Guard(imported.Day);
                if (Has(imported.Day)) throw new ArchiveProblem(imported.Day.Key() + " 已经有日记，未覆盖原件。");
                DayArchive.VerifyPhotos(tmp, imported);
                if (File.Exists(dest))
                {
                    filename = SafeName(imported.Day.Key());
                    dest = Path.Combine(DirectoryPath, filename);
                }
                File.Move(tmp, dest);
                lock (_gate) _files[imported.Day] = filename;
                return imported.Relocate(filename);
            }
            finally { RemoveTemp(tmp); }
        }

        public string Export(Entry entry, DateTimeOffset stamp, bool keepSaveTime = false)
        {
            Directory.CreateDirectory(ExportPath);
            string prefix = Path.GetFileNameWithoutExtension(entry.FileName ?? entry.Day.Key());
            if (prefix.Length>65) prefix = prefix.Substring(0,char.IsHighSurrogate(prefix[64]) ? 64 : 65);
            string stem = prefix + "_" + stamp.ToString("yyyyMMdd_HHmmss_fff", JournalDate.Invariant);
            string fileName = SafeName(stem);
            string path = Path.Combine(ExportPath, fileName);
            for (int n=2; File.Exists(path); n++) path = Path.Combine(ExportPath,SafeName(stem+"_"+n));
            string tmp = NewTemporaryPath(ExportPath);
            try
            {
                using (var source = entry.FileName == null || !entry.Photos.Any(p => p.Pending == null) ? null :
                    DayArchive.OpenFile(Path.Combine(DirectoryPath, entry.FileName)))
                using (var dest = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    DayArchive.Write(dest, entry, keepSaveTime ? entry.SavedAt ?? stamp : stamp, source);
                    dest.Flush(true);
                }
                File.Move(tmp, path);
                return path;
            }
            finally { RemoveTemp(tmp); }
        }

        public List<SearchHit> Search(string term, CancellationToken token)
        {
            term = term.Trim();
            var result = new List<SearchHit>();
            KeyValuePair<DateTime, string>[] all;
            lock (_gate) all = _files.Where(x => !_conflicts.Contains(x.Key)).OrderByDescending(x => x.Key).ToArray();
            foreach (var pair in all)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    string text = DayArchive.Read(Path.Combine(DirectoryPath, pair.Value), true).Text;
                    int i = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                    if (i < 0 && pair.Key.Key().IndexOf(term, StringComparison.Ordinal) < 0 &&
                        Path.GetFileNameWithoutExtension(pair.Value).IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    int start = Math.Max(i - 14, 0);
                    if (start > 0 && char.IsLowSurrogate(text[start])) start--;
                    int n = Math.Min(90, text.Length - start);
                    if (n > 0 && char.IsHighSurrogate(text[start + n - 1])) n--;
                    string preview = text.Substring(start, n).Replace("\r", " ").Replace("\n", " ").Trim();
                    result.Add(new SearchHit(pair.Key, (start > 0 ? "…" : "") +
                        (preview.Length > 0 ? preview : "仅照片") + (start + n < text.Length ? "…" : "")));
                    if (result.Count >= 100) break;
                }
                catch (Exception ex) when (!(ex is OperationCanceledException || ex is OutOfMemoryException))
                {
                    // A broken entry must not prevent finding unrelated days.
                }
            }
            return result;
        }
    }
}
