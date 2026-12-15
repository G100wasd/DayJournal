using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using DayJournal.Storage;

namespace DayJournal.Tests
{
    public static partial class Check
    {
        private static readonly List<string> Report = new List<string>();
        private static int PassedChecks => Report.Count(line => line.StartsWith("PASS  ",StringComparison.Ordinal));
        private static void That(bool ok, string message)
        {
            if (!ok) throw new Exception("FAIL: " + message);
            Report.Add("PASS  " + message);
        }
        private static void Refuses<T>(Action action, string message) where T : Exception
        {
            try { action(); } catch (T) { That(true, message); return; }
            throw new Exception("Should reject: " + message);
        }

        internal static readonly byte[] SmallPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        internal static readonly DateTime Jan1 = new DateTime(2026, 1, 1);
        internal static readonly DateTimeOffset Jan2 = new DateTimeOffset(2026, 1, 2, 0, 20, 0, TimeSpan.FromHours(8));

        public static string Run(string root)
        {
            Report.Clear();
            string sandbox = Path.Combine(root, ".test", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(sandbox);
            try
            {
                Dates();
                LaunchOptions(sandbox);
                ReleaseLayout(sandbox);
                Files(sandbox);
                Processes(sandbox);
                Extended(sandbox);
                return string.Join(Environment.NewLine, Report) + "\nTotal checks " + PassedChecks;
            }
            finally
            {
                if (Path.GetDirectoryName(sandbox) == Path.Combine(root, ".test") && Directory.Exists(sandbox))
                    Directory.Delete(sandbox, true);
            }
        }
        static partial void Extended(string sandbox);

        private static void LaunchOptions(string root)
        {
            That(Bootstrap.ParseArguments(Array.Empty<string>())==(false,(string?)null),
                "normal launch opens the existing notebook with its current settings");
            var file=Path.Combine(root,"含 空格的文件名.dayJournal");
            That(Bootstrap.ParseArguments(new[]{file,"--skip-animation"})==(true,file),
                "file drop and skipping the animation preserve the whole Unicode path");
            Refuses<ArgumentException>(()=>Bootstrap.ParseArguments(new[]{"--unknown"}),"refuse unknown launch options");
            Refuses<ArgumentException>(()=>Bootstrap.ParseArguments(new[]{file,file}),"refuse multiple drop paths");
            Refuses<ArgumentException>(()=>Bootstrap.ParseArguments(new[]{"notes.txt"}),"refuse unrelated drop files");
        }

        private static void ReleaseLayout(string sandbox)
        {
            var project=Directory.CreateDirectory(Path.Combine(sandbox,"项目 副本")).FullName;
            var release=Directory.CreateDirectory(Path.Combine(project,"release")).FullName;
            That(Bootstrap.NotebookRoot(release)==release,
                "standalone folder named release stays portable");
            File.WriteAllText(Path.Combine(project,"DayJournal.sln"),"");
            That(Bootstrap.NotebookRoot(release)==release,
                "a solution alone does not redirect the notebook");
            Directory.CreateDirectory(Path.Combine(project,"src"));
            File.WriteAllText(Path.Combine(project,"src","DayJournal.csproj"),"");
            var root=Bootstrap.NotebookRoot(release+Path.DirectorySeparatorChar);
            That(root==project && Bootstrap.NotebookRoot(project)==project,
                "project release and original root point to the same notebook");
            That(Bootstrap.NotebookRoot(Path.Combine(project,"Release"))==project,
                "resolve the project on Windows regardless of release folder capitalization");
            using var notebook=new Notebook(root);
            notebook.Scan();
            That(!notebook.Has(Jan1) && !Directory.EnumerateFiles(notebook.DirectoryPath).Any(),
                "first launch leaves a clean notebook empty");
            notebook.Save(new Entry(Jan1,"路径测试"),Jan2);
            That(notebook.Open(Jan1).Text=="路径测试" && notebook.StatePath==Path.Combine(project,".local") &&
                notebook.DirectoryPath==Path.Combine(project,"日记") && !Directory.EnumerateFileSystemEntries(release).Any(),
                "writing and reopening a journal keeps release free of private data");
            string input=Path.Combine(sandbox,"带图 导入.dayJournal");
            WritePhotoArchive(input,Jan1.AddDays(2));
            var options=Bootstrap.ParseArguments(new[]{input});
            var first=notebook.Import(options.OpenFile!);
            That(first.Text==FixtureText && first.Photos.Count==3 && first.Day==Jan1.AddDays(2),
                "open an external archive with three generated PNGs");
            var path=Path.Combine(notebook.DirectoryPath,first.FileName!);
            var reopened=notebook.Import(path);
            DayArchive.VerifyPhotos(path,reopened);
            That(reopened.Day==first.Day && reopened.Photos.Count==3 &&
                 File.ReadAllBytes(input).SequenceEqual(File.ReadAllBytes(path)) &&
                 Directory.EnumerateFiles(notebook.DirectoryPath,"*.dayJournal").Count()==2,
                 "opening an internal archive preserves the original and creates no duplicate");
        }

        private static void Dates()
        {
            var feb = new DateTime(2024, 2, 1);
            That(feb.Grid().Count(d => d?.Month == 2) == 29, "leap February");
            That(new DateTime(2026, 3, 1).Grid().Count() == 42, "six week month");
            That(new DateTime(2026, 12, 1).Grid().First()!.Value.DayOfWeek == DayOfWeek.Monday, "Monday first");
            That(new DateTime(2024, 12, 31).Step(1).Key() == "2025-01-01", "forward year boundary");
            That(Jan1.StepMonth(-1).Key() == "2025-12-01", "backward year boundary");
            That(JournalDate.Last.Step(1) == JournalDate.Last && JournalDate.First.StepMonth(-1) == JournalDate.First &&
                JournalDate.Last.Grid().Last() == null, "date limits");
            That(JournalDate.CountCharacters(" 落日 🌄\r\n") == 3, "Unicode character count");
            That(Jan2.ShortStamp() == "JAN 02" && Jan2.WeekStamp() == "FRI  2026", "abbreviated actual local date");
        }

        private static void Files(string root)
        {
            using var book = new Notebook(root);
            book.Scan();
            That(!book.Has(Jan1) && book.Open(Jan1).FileName == null, "visiting blank day creates no file");
            Refuses<ArchiveProblem>(() => new Notebook(root).Dispose(), "single writer");
            const string raw = "# 新年\r\n\r\n补写 🌄 **大风**\n<!-- dayJournal:photos -->\n\n  ";
            var small = Photo.Create(SmallPng);
            var draft = book.Open(Jan1).Edit(raw, new[] { small }, Jan2.AddSeconds(-2));
            Entry first = book.Save(draft, Jan2);
            string file = Path.Combine(book.DirectoryPath, first.FileName!);
            That(File.Exists(file) && first.FileName == "2026-01-01.dayJournal", "custom suffix on selected date");
            using (var zip = new ZipArchive(File.OpenRead(file), ZipArchiveMode.Read))
            {
                That(zip.GetEntry("index.md") != null && zip.GetEntry("manifest.json") != null &&
                    zip.GetEntry(small.Path) != null && zip.Entries.Count == 3, "MDZ structure");
                using var sr = new StreamReader(zip.GetEntry("index.md").Open());
                That(sr.ReadToEnd().Contains("](./" + small.Path + ")"), "relative photo references");
            }
            book.Scan();
            var page = book.Open(Jan1);
            That(page.Text == raw && page.Photos.Count == 1 && page.Photos[0].Pending == null, "exact body round-trip");
            That(page.SavedAt == Jan2 && page.SavedAt.Value.Offset == TimeSpan.FromHours(8) &&
                page.Day == Jan1 && !book.Has(Jan2.Date), "midnight separation with UTC offset");
            That(book.PhotoBytes(page, page.Photos[0]).SequenceEqual(SmallPng), "PNG unchanged");
            Entry renamed = book.Rename(page, "去看雪.dayJournal");
            book.Scan();
            That(!File.Exists(file) && book.Open(Jan1).FileName == "去看雪.dayJournal", "custom basename indexes by manifest");
            var second = book.Save(renamed.Edit("又下雪了", renamed.Photos, Jan2), Jan2.AddDays(2));
            That(second.CreatedAt == page.CreatedAt && second.SavedAt == Jan2.AddDays(2), "retain first written time");
            That(book.PhotoBytes(second, second.Photos[0]).SequenceEqual(SmallPng), "stream intact existing photo");
            Refuses<ArchiveProblem>(() => book.Save(renamed, Jan2), "reject a stale revision");
            That(book.HasBackup(Jan1) && book.Restore(second).Text == raw, "previous-version recovery");
            That(book.Restore(book.Open(Jan1)).Text == "又下雪了", "recovery reversible");
            var third = book.Save(book.Open(Jan1).Edit("晴天", Array.Empty<Photo>(), Jan2), Jan2.AddDays(5));
            That(book.Open(Jan1).Photos.Count == 0, "removed photo drops out of ZIP");
            That(book.Search("晴", default).Single().Date == Jan1 &&
                book.Search("去看雪", default).Count == 1 && book.Search("2026-01", default).Count == 1, "local search");
            Refuses<OperationCanceledException>(() => book.Search("晴", new CancellationToken(true)), "cancel stale search");
            var file2 = book.Save(new Entry(Jan1.Step(1), "independent"), Jan2, "次日");
            Refuses<ArchiveProblem>(() => book.Rename(file2, "去看雪"), "never replace existing filename");
            Refuses<InvalidDataException>(() => book.Save(third.Edit("changed", Enumerable.Repeat(small, 2), Jan2),
                Jan2), "interrupt malformed write");
            That(book.Open(Jan1).Text == third.Text && Directory.GetFiles(book.DirectoryPath, "*.tmp").Length == 0,
                "original survives interrupted write");
            foreach (string invalid in new[] { "", "..", @"..\outside", "CON", "NUL.txt", "bad?", "a:b", "x/y" })
                Refuses<ArchiveProblem>(() => Notebook.SafeName(invalid), "invalid filename " + invalid);
            string exported = book.Export(third, Jan2);
            That(DayArchive.Read(exported).Text == third.Text, "export readable standalone copy");
            using var other = new Notebook(Path.Combine(root, "second-book"));
            That(other.Import(exported).Day == Jan1, "import preserves date");
            Refuses<ArchiveProblem>(() => other.Import(exported), "import duplicate day");
            File.Copy(exported, Path.Combine(book.DirectoryPath, "冲突.dayJournal"));
            book.Scan();
            Refuses<ArchiveProblem>(() => book.Open(Jan1), "ambiguous copy protected");
            File.WriteAllText(Path.Combine(book.DirectoryPath, "2027-03-01.dayJournal"), "broken");
            book.Scan();
            That(book.Warnings.Length == 2 && book.Open(Jan1.AddDays(1)).Text == "independent", "isolate damaged archive");
            Refuses<ArchiveProblem>(() => book.Open(new DateTime(2027,3,1)), "damaged dated file protected");
        }

        private static void Processes(string root)
        {
            using var book = new Notebook(Path.Combine(root, "restart"));
            book.Scan();
            var page = book.Save(new Entry(Jan1, "old"), Jan2);
            string path = Path.Combine(book.DirectoryPath, page.FileName!);
            using (var zip = new ZipArchive(File.Open(path, FileMode.Open), ZipArchiveMode.Update))
            {
                zip.GetEntry("index.md").Delete();
                using var writer = new StreamWriter(zip.CreateEntry("index.md").Open());
                writer.Write("external");
            }
            Refuses<InvalidDataException>(() => book.Open(Jan1), "detect changed ZIP body");
            Refuses<ArchiveProblem>(() => book.Save(page.Edit("new", page.Photos, Jan2), Jan2), "external edit conflict");
            using (var zip = new ZipArchive(File.Open(path, FileMode.Open), ZipArchiveMode.Update))
                zip.CreateEntry("../outside.png");
            Refuses<InvalidDataException>(() => book.Open(Jan1), "reject unexpected paths");
            That(!File.Exists(Path.Combine(root, "restart", "outside.png")), "never extracts paths");
        }
    }
}
