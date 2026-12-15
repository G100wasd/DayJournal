using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace DayJournal.Tests
{
    public static partial class Check
    {
        public static string Performance(string root)
        {
            var log = new StringBuilder();
            using var process = Process.GetCurrentProcess();
            var elapsed = Stopwatch.StartNew();
            void Sample(string name)
            {
                process.Refresh();
                log.AppendLine(FormattableString.Invariant(
                    $"{name} t={elapsed.Elapsed.TotalSeconds:0.00}s  WS={process.WorkingSet64/1048576.0:0.0} MiB | Private={process.PrivateMemorySize64/1048576.0:0.0} MiB | managed={GC.GetTotalMemory(false)/1048576.0:0.0} MiB"));
            }
            async Task Idle(string label)
            {
                var cpu = process.TotalProcessorTime;
                var timer = Stopwatch.StartNew();
                await Task.Delay(5400);
                double used = (process.TotalProcessorTime - cpu).TotalMilliseconds;
                double time = timer.Elapsed.TotalMilliseconds;
                log.AppendLine(FormattableString.Invariant(
                    $"{label} idle CPU {used:0.0}ms / {time:0.0}ms; normalized {100*used/time/Environment.ProcessorCount:0.000}% of {Environment.ProcessorCount} logical CPUs"));
                Sample(label);
            }
            Sample("PowerShell host + test assembly");
            return InWindow(root,false,async (w,book,folder) =>
            {
                log.AppendLine("Tier " + (RenderCapability.Tier >> 16) + ", animation " + SystemParameters.ClientAreaAnimation);
                Sample("After opening");
                await Idle("Initial");
                var stopwatch=Stopwatch.StartNew();
                for (int i=0; i<18; i++)
                {
                    await w.NavigateAsync(Jan1.Step((i+1)%2));
                    if ((i+1)%6 == 0) Sample("After " + (i+1) + " turns");
                }
                log.AppendLine("Average turn " + (int)(stopwatch.Elapsed.TotalMilliseconds/18)+" ms");
                await Idle("After flips");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                log.AppendLine("Motion children " + w.Motion.Children.Count + " rendered frames " + w.Turns.RenderedFrames);
                File.WriteAllText(Path.Combine(folder,"profile.txt"),log.ToString());
                return log.ToString();
            },openPhotoPage:true);
        }
    }
}
