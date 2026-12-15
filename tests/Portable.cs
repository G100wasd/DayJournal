using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using DayJournal.Storage;

namespace DayJournal.Tests
{
    public static partial class Check
    {
        // A separate process must work with only the EXE, in a directory with a space
        // and non-ASCII characters, regardless of the launcher's current directory.
        public static string Portable(string root)
        {
            Report.Clear();
            string sandbox = Path.Combine(root,".test",Guid.NewGuid().ToString("N"));
            string folder = Path.Combine(sandbox,"日记本 便携版");
            string cwd = Path.Combine(sandbox,"launcher");
            string exe = Path.Combine(folder,"DayJournal.exe");
            string library = Path.Combine(folder,"日记");
            string published = Path.Combine(root,"release","DayJournal.exe");
            const string text = "第一次启动。Day Journal 42";
            const string edit = "关窗前的修改。第二次打开。";
            try
            {
                Directory.CreateDirectory(folder);
                Directory.CreateDirectory(cwd);
                File.Copy(published,exe);
                That(File.ReadAllBytes(exe).SequenceEqual(File.ReadAllBytes(typeof(Bootstrap).Assembly.Location)),
                    "published EXE matches the assembly under test");
                That(Directory.GetFileSystemEntries(folder).Length==1 && !File.Exists(exe+".config"),
                    "clean release folder starts with exactly one executable");

                void Launch(string args, Action<Process,AutomationElement> test)
                {
                    var mode = args.Length==0 ? "blank launch" : "open file";
                    using var app = Process.Start(new ProcessStartInfo(exe,args) {
                        WorkingDirectory = cwd, UseShellExecute = false, CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden
                    }) ?? throw new Exception("Could not start the packaged notebook.");
                    try
                    {
                        WaitForApp(app,() => {
                            app.Refresh();
                            return app.MainWindowHandle != IntPtr.Zero;
                        },"application window");
                        var window = AutomationElement.FromHandle(app.MainWindowHandle);
                        if (window.Current.ProcessId != app.Id || !window.Current.Name.StartsWith("Day Journal"))
                            throw new Exception("Unexpected window for the test process.");
                        string status = "";
                        try
                        {
                            WaitForApp(app,()=>{
                                var close=Find(window,"CloseButton");
                                var editor=Find(window,"Editor");
                                var readOnly=editor==null || EditorValue(window).Current.IsReadOnly;
                                status = $"close={close!=null}, editor={editor!=null}, readOnly={readOnly}";
                                return close!=null && !readOnly;
                            },"bookmarks inserted and editor writable");
                        }
                        catch (TimeoutException)
                        {
                            throw new TimeoutException(mode+" not ready: "+status+
                                ", status="+Find(window,"StateButton")?.Current.Name+
                                ", title="+window.Current.Name);
                        }
                        test(app,window);
                        InvokeButton(window,"CloseButton");
                        That(app.WaitForExit(8000) && app.ExitCode==0,"close bookmark exits the EXE normally");
                    }
                    finally
                    {
                        if (!app.HasExited)
                        {
                            app.CloseMainWindow();
                            if (!app.WaitForExit(4500)) throw new Exception("Test window did not close: "+app.Id);
                        }
                    }
                }

                Launch("",(app,window)=>{
                    Thread.Sleep(650);
                    app.Refresh();
                    TimeSpan cpu = app.TotalProcessorTime;
                    var timer = Stopwatch.StartNew();
                    Thread.Sleep(3500);
                    app.Refresh();
                    Report.Add(FormattableString.Invariant(
                        $"EXE with blank diary, WS {app.WorkingSet64/1048576.0:0.0} MiB, private {app.PrivateMemorySize64/1048576.0:0.0} MiB, idle CPU {(app.TotalProcessorTime-cpu).TotalMilliseconds:0.0} ms / {timer.ElapsedMilliseconds} ms"));
                    That(Directory.Exists(library) && Directory.GetFiles(library).Length==0 &&
                         Directory.GetFileSystemEntries(cwd).Length==0,"notebook created beside the EXE, not in working directory");
                    EditorValue(window).SetValue(text);
                    InvokeButton(window,"Ribbon");
                    WaitForApp(app,()=>Directory.GetFiles(library,"*.dayJournal").Length==1,"saved archive");
                    That(DayArchive.Read(Directory.GetFiles(library,"*.dayJournal").Single()).Text==text,
                        "packaged application saves Unicode text through the ribbon");
                    NextAndBack(app,window,text);
                    That(Directory.GetFiles(library,"*.dayJournal").Length==1,"turning both ways preserves the entry without saving a blank page");
                });
                string saved = Directory.GetFiles(library,"*.dayJournal").Single();
                Launch("--skip-animation \""+saved+"\"",(app,window)=>{
                    That(EditorValue(window).Current.Value==text,"relaunch from an existing archive loads its text");
                    EditorValue(window).SetValue(edit);
                });
                That(DayArchive.Read(saved).Text==edit && !File.Exists(Path.Combine(folder,".local","book.lock")),
                    "close flushes pending edits and releases the file lock");
                That(Directory.GetFiles(folder).Length==1 && Directory.GetFileSystemEntries(cwd).Length==0,
                    "no extracted dependencies or diary artifacts in the launcher's directory");
                string input=Path.Combine(sandbox,"导入 测试.dayJournal");
                WritePhotoArchive(input,DayArchive.Read(saved).Day.AddDays(-1));
                var before=File.ReadAllBytes(input);
                Launch("--skip-animation \""+input+"\"",(app,window)=>{
                    That(EditorValue(window).Current.Value==FixtureText,
                        "launch argument imports a journal from outside the notebook");
                    EditorValue(window).SetValue("导入后编辑");
                });
                var imported=DayArchive.Read(Path.Combine(library,Path.GetFileName(input)));
                That(imported.Text=="导入后编辑","first edit after import is saved");
                That(imported.Photos.Count==3,"imported entry retains all three photos");
                That(DayArchive.Read(saved).Text==edit,"import leaves the other entry untouched");
                That(before.SequenceEqual(File.ReadAllBytes(input)),"external original stays byte-identical");
                return string.Join(Environment.NewLine,Report);
            }
            finally
            {
                if (Path.GetDirectoryName(sandbox)==Path.Combine(root,".test") && Directory.Exists(sandbox))
                    Directory.Delete(sandbox,true);
            }
        }

        private static AutomationElement? Find(AutomationElement window, string id) =>
            window.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,id));
        private static ValuePattern EditorValue(AutomationElement window) =>
            (ValuePattern)Find(window,"Editor")!.GetCurrentPattern(ValuePattern.Pattern);
        private static void InvokeButton(AutomationElement window,string id) =>
            ((InvokePattern)Find(window,id)!.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        private static void NextAndBack(Process process, AutomationElement window, string expected)
        {
            // WPF can change the text while the paper is still moving. Read the
            // editor and the bookmark together before sending the next request.
            void WaitForPage(string text,string description)
            {
                int settled=0;
                WaitForApp(process,()=>{
                    var editor=EditorValue(window).Current;
                    bool ready=!editor.IsReadOnly && editor.Value==text && Find(window,"CloseButton")!=null;
                    settled=ready ? settled+1 : 0;
                    return settled>=2;
                },description);
            }
            WaitForPage(expected,"settled written page");
            InvokeButton(window,"DayAfter");
            WaitForPage("","following page");
            InvokeButton(window,"DayBefore");
            WaitForPage(expected,"return to written page");
        }
        private static void WaitForApp(Process process,Func<bool> ready,string label)
        {
            var timer=Stopwatch.StartNew();
            while (!ready())
            {
                if (process.HasExited) throw new Exception("Process stopped while waiting for "+label+" ("+process.ExitCode+")");
                if (timer.ElapsedMilliseconds>12000) throw new TimeoutException("Waiting for "+label);
                Thread.Sleep(60);
            }
        }
    }
}
