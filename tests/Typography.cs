using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using DayJournal.Design;

namespace DayJournal.Tests
{
    public static partial class Check
    {
        // Inspect glyphs WPF actually drew. A composite family's name alone cannot
        // distinguish a working script map from one fallback font taking every run.
        private static IEnumerable<GlyphRun> DrawnRuns(Drawing? drawing)
        {
            if (drawing is GlyphRunDrawing glyph) yield return glyph.GlyphRun;
            if (drawing is DrawingGroup group)
                foreach (var child in group.Children)
                    foreach (var run in DrawnRuns(child)) yield return run;
        }

        private static IEnumerable<GlyphRun> DrawnRuns(Visual visual)
        {
            foreach (var run in DrawnRuns(VisualTreeHelper.GetDrawing(visual))) yield return run;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(visual);i++)
                if (VisualTreeHelper.GetChild(visual,i) is Visual child)
                    foreach (var run in DrawnRuns(child)) yield return run;
        }

        private static string DrawnBy(Visual visual,string file)
        {
            return string.Concat(DrawnRuns(visual)
                .Where(run => run.Characters != null && string.Equals(file,
                    Path.GetFileName(run.GlyphTypeface.FontUri.LocalPath),StringComparison.OrdinalIgnoreCase))
                .SelectMany(run => run.Characters));
        }

        public static string Typography(string root)
        {
            Report.Clear();
            InWindow(root,true,async (w,book,folder) =>
            {
                const string song="simsun.ttc", hei="simhei.ttf";
                const string text="今天，读到一句话。\r\n\r\nTake your time.\r\n\r\n晚上 20:15，沿着江边走了 3 公里。\r\n\r\n第 2 天，继续读 Chapter 12。";
                w.UpdateLayout();
                That(DrawnBy(w.Hint,song).Contains("写下"),"empty page prompt uses SimSun");
                That(DrawnBy(w.MonthTitle,song)=="年月" && DrawnBy(w.MonthTitle,hei).Contains("2026"),
                    "month heading uses both requested typefaces");
                That(DrawnBy(w.Dates,hei).Contains("23") && DrawnBy(w.TodayButton,song)=="今天",
                    "calendar numbers use SimHei, button labels use SimSun");
                That(DrawnBy(w.TimeLabel,hei)=="00:20" && DrawnBy(w.StampDate,hei)=="JAN 02" &&
                    DrawnBy(w.StampYear,hei).Contains("2026"),"clock and English dates use SimHei");
                That(DrawnBy(w.DayLabel,song).Contains("星期五") && DrawnBy(w.DayLabel,hei).Contains("2026"),
                    "date footer separates Chinese from digits");
                w.Editor.Text=text;
                await w.NavigateAsync(Jan1);
                await w.NavigateAsync(Jan2.Date);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                That(w.Editor.Text==text && w.Characters.Text==JournalDate.CountCharacters(text)+" 字",
                    "mixed text and character count survive save and reload");
                Snap(w,folder,"mixed-script");
                var chinese=DrawnBy(w.Editor,song);
                var latin=DrawnBy(w.Editor,hei);
                That(chinese.Contains("今天，读到一句话。") && chinese.Contains("公里。") &&
                    latin.Contains("Take your time.") && latin.Contains("Chapter 12") && latin.Contains("20:15"),
                    "mixed editor line uses SimSun for Chinese and SimHei for Latin and numbers");
                That(DrawnRuns(w.Editor).All(r=>r.GlyphTypeface.StyleSimulations==StyleSimulations.None),
                    "no synthetic italics or bold in the editor");
                w.Editor.Text="中文，ＡＢＣ１２３！ABC0123456789";
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                That(DrawnBy(w.Editor,hei).Contains("ＡＢＣ１２３") && DrawnBy(w.Editor,hei).Contains("ABC0123456789") &&
                    DrawnBy(w.Editor,song).Contains("中文，"),"full-width letters and numbers retain Chinese punctuation");
                Click(w.BookButton);
                Click(ByText(w,"书写偏好"));
                Snap(w,folder,"font-settings");
                That(DrawnBy(w.DialogTitle,song)=="书写偏好" && DrawnBy(w.DialogBody,hei).Contains("4096"),
                    "menu labels and digits use the same map");
                Click(ByText(w,"楷体"));
                Click(ByText(w,"完成"));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                That(DrawnBy(w.Editor,hei).Contains("ABC0123456789") && DrawnBy(w.Editor,"simkai.ttf").Contains("中文"),
                    "changing the Chinese preference leaves English and numbers unchanged");
                var cover=new CoverArt { Width=620,Height=780 };
                cover.Measure(new Size(620,780));
                cover.Arrange(new Rect(0,0,620,780));
                cover.UpdateLayout();
                That(!DrawnRuns(cover).Any(),"the supplied artwork has no title or other text overlay");
                CheckCover(w);
                return "";
            },seed:false);
            return string.Join(Environment.NewLine,Report);
        }
    }
}
