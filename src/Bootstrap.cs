using System;
using System.IO;
using System.Threading;
using System.Windows;
using DayJournal.Storage;

namespace DayJournal
{
    public static class Bootstrap
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                string root = NotebookRoot(AppDomain.CurrentDomain.BaseDirectory);
                var options = ParseArguments(args);
                Run(root,options.SkipAnimation,options.OpenFile);
                return 0;
            }
            catch (Exception error)
            {
                string detail = error is UnauthorizedAccessException
                    ? "无法写入日记文件夹。请将日记本放到有写入权限的本机文件夹再打开。"
                    : error.GetBaseException().Message;
                MessageBox.Show(detail,"Day Journal · 无法打开日记本",MessageBoxButton.OK,MessageBoxImage.Warning);
                return 1;
            }
        }

        // The project's release folder contains only distributable files. An EXE
        // copied elsewhere stays portable, even if its folder is also named release.
        internal static string NotebookRoot(string programDirectory)
        {
            var dir = new DirectoryInfo(Notebook.LocalPath(programDirectory));
            if (string.Equals(dir.Name,"release",StringComparison.OrdinalIgnoreCase) &&
                dir.Parent is DirectoryInfo project &&
                File.Exists(Path.Combine(project.FullName,"DayJournal.sln")) &&
                File.Exists(Path.Combine(project.FullName,"src","DayJournal.csproj")))
                return project.FullName;
            return dir.FullName;
        }

        internal static (bool SkipAnimation, string? OpenFile) ParseArguments(string[] args)
        {
            bool skip = false;
            string? file = null;
            foreach (string arg in args)
            {
                if (string.IsNullOrWhiteSpace(arg)) continue;
                if (arg == "--skip-animation") skip = true;
                else if (file == null && string.Equals(Path.GetExtension(arg),DayArchive.Extension,StringComparison.OrdinalIgnoreCase))
                    file = Notebook.LocalPath(arg);
                else throw new ArgumentException("请一次选择一个本机 .dayJournal 文件。");
            }
            return (skip,file);
        }

        private static void Run(string root, bool skipAnimation, string? openFile)
        {
            if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
                throw new InvalidOperationException("请双击 DayJournal.exe 启动日记本。");
            using var book = new Notebook(root);
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            var window = new JournalWindow(book, skipAnimation, openFile);
            app.Run(window);
        }
    }
}
