using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Threading;
using DayJournal.Design;
using DayJournal.Storage;

namespace DayJournal.Tests
{
    public static partial class Check
    {
        private static void Click(ButtonBase button)
        {
            if (!button.IsEnabled || !button.IsVisible)
                throw new InvalidOperationException("Unavailable " + button.Name + " " + button.Content);
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,button));
        }

        private static async Task WaitUntil(Func<bool> complete, string label, int timeout = 8000)
        {
            var end = DateTime.UtcNow.AddMilliseconds(timeout);
            while (!complete())
            {
                if (DateTime.UtcNow > end) throw new TimeoutException("Waiting for " + label);
                await Task.Delay(25);
            }
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }

        private static T? FirstChild<T>(DependencyObject parent, Func<T, bool>? predicate=null) where T:class
        {
            if (parent is T item && (predicate == null || predicate(item))) return item;
            for (int i=0; i<VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var result = FirstChild(VisualTreeHelper.GetChild(parent,i),predicate);
                if (result != null) return result;
            }
            return null;
        }

        private static Button ByText(JournalWindow window,string label)
        {
            window.UpdateLayout();
            return FirstChild<Button>(window.DialogBody,b => b.Content as string == label ||
                FirstChild<TextBlock>(b,t => t.Text == label) != null) ??
                throw new InvalidOperationException("Missing " + label);
        }

        public static string Interaction(string root)
        {
            Report.Clear();
            InWindow(root,true,TestWindow,(book) =>
            {
                That(book.Open(Jan2.Date).Text == "关窗前最后一笔","close waits for last keystroke");
            },closeByBookmark:true);
            return string.Join(Environment.NewLine,Report) + "\nTotal window checks " + PassedChecks;
        }

        private static async Task<string> TestWindow(JournalWindow w,Notebook book,string folder)
        {
            void TestTransparency(string stage)
            {
                w.UpdateLayout();
                var frame = PageTurn.Raster(w.Frame,(int)w.Frame.ActualWidth,(int)w.Frame.ActualHeight);
                int Alpha(int x,int y)
                {
                    var pixel = new byte[4];
                    frame.CopyPixels(new Int32Rect(x,y,1,1),pixel,4,0);
                    return pixel[3];
                }
                int width=frame.PixelWidth,height=frame.PixelHeight;
                That(Alpha(2,2)==0 && Alpha(80,9)==0 && Alpha(width-8,28)==0 && Alpha(width-80,9)==0 &&
                    Alpha(width/2,9)==0 && Alpha(width/2,29)==255 && Alpha(2,height/2)==0 && Alpha(width-2,height-1)==0 &&
                    Alpha(width/2,height/2)==255, stage+" alpha: clear margins and opaque sheet");
            }
            var hwnd=(HwndSource)PresentationSource.FromVisual(w);
            That(w.AllowsTransparency && hwnd.CompositionTarget.UsesPerPixelOpacity &&
                hwnd.CompositionTarget.BackgroundColor.A == 0,"native per-pixel transparency");
            TestTransparency("notebook");
            Point Center(Button b) => b.TranslatePoint(new Point(b.ActualWidth/2,b.ActualHeight/2),w.Frame);
            bool Hits(Button b) => w.Frame.InputHitTest(Center(b)) is DependencyObject hit &&
                (ReferenceEquals(b,hit) || b.IsAncestorOf(hit));
            That(w.FindName("Palette")==null && w.FindName("MinButton")==null && w.FindName("MaxButton")==null &&
                w.Frame.RowDefinitions.Count==0,"no toolbar or window control row");
            That(Center(w.CloseButton).X > w.Frame.ActualWidth*.84 && Center(w.CloseButton).X > Center(w.Ribbon).X &&
                Center(w.CloseButton).Y==Center(w.Ribbon).Y && Hits(w.Ribbon) && Hits(w.CloseButton) &&
                w.Ribbon.Style==w.CloseButton.Style, "two matching, reachable bookmarks at the top of the right page");
            That(Hits(w.BookButton) && w.Calendar.IsAncestorOf(w.BookButton),"menu on the calendar page");
            Click(w.BookButton);
            Click(ByText(w,"最小化窗口"));
            That(w.WindowState==WindowState.Minimized, "minimize command");
            w.WindowState=WindowState.Normal;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            That(w.Frame.InputHitTest(new Point(w.Frame.ActualWidth/2,9)) == null,"transparent margin has no WPF input target");
            async Task Done() { await WaitUntil(() => !w.Busy, "navigation"); }
            void PressDay(DateTime date)
            {
                w.UpdateLayout();
                var button = w.Dates.Children.OfType<DayCell>().Single(x => x.Date == date);
                var point = button.TranslatePoint(new Point(button.ActualWidth/2,button.ActualHeight/2),w.Frame);
                That(ReferenceEquals(w.Frame.InputHitTest(point),button), "calendar cell hit testing " + date.Key());
                Click(button);
            }
            That(!w.Busy && w.Editor.IsEnabled && !w.Editor.IsReadOnly && w.Current.Day == Jan2.Date, "ready on local day");
            That(w.Dates.Children.Count == 35 && w.DayLabel.Text.Contains("星期五"),"January 2026 geometry");
            PressDay(Jan1);
            await Done();
            That(w.Turns.RenderedFrames==0 && Hits(w.CloseButton) && Hits(w.Ribbon),
                "motion disabled keeps bookmarks immediately available");
            That(w.Current.Day==Jan1 && w.StampDate.Text=="JAN 02" && w.TimeLabel.Text=="00:20" &&
                w.DayLabel.Text==Jan1.PageLabel(),"actual time and entry day visible simultaneously");
            That(w.Cards.Children.Count == 3 && !w.EmptyPhoto.IsVisible,"thumbnails from saved PNGs");
            Click((Button)w.Cards.Children[1]);
            await WaitUntil(() => w.FullImage.Source != null,"lightbox");
            That(w.PictureInfo.Text.EndsWith("2  /  3"),"open second image");
            Snap(w,folder,"picture");
            TestTransparency("lightbox");
            Click(w.NextImage);
            await WaitUntil(() => w.FullImage.Source != null,"next photo");
            That(!w.NextImage.IsEnabled && w.PrevImage.IsEnabled,"lightbox bounds");
            Click(w.RemoveImage);
            That(w.Veil.IsVisible && !w.Lightbox.IsVisible,"remove confirmation");
            Click(ByText(w,"取消"));
            That(book.Open(Jan1).Photos.Count == 3,"cancel does not modify file");
            Click(w.MonthAfter);
            That(w.Current.Day == Jan1 && w.MonthTitle.Text.Contains("2 月"),"browsing months does not change active page");
            Click(w.PageDate);
            That(w.MonthTitle.Text == Jan1.MonthLabel(),"footer returns to active month");
            Click(w.PickMonth);
            Snap(w,folder,"months");
            Click(ByText(w,"3 月"));
            That(w.Dates.Rows == 6 && w.Dates.Children.Count == 42,"six-week layout");
            Snap(w,folder,"six-weeks");
            Click(w.TodayButton); await Done();
            That(w.Current.Day == Jan2.Date && w.Cards.Children.Count == 0 && w.EmptyPhoto.IsVisible &&
                w.Editor.Text.Length == 0 && !w.Editor.CanUndo,"no text/photos/undo leaked across dates");

            const string twoLines="第一行。\r\n第二行。";
            w.Editor.Text = twoLines;
            await WaitUntil(() => book.Has(Jan2.Date) && w.StateButton.Content as string == "已保存","debounce");
            That(book.Open(Jan2.Date).Text==twoLines && w.Editor.Text==twoLines,
                "autosave preserves both lines and the original line ending");
            That(w.Characters.Text=="8 字","autosave count excludes line endings");
            w.Editor.Text="启动一次保存";
            Task<bool> ongoing = w.SaveAsync();
            That(w.Characters.Text=="6 字","immediate save flushes the pending character count");
            w.Editor.Text="保存过程中又打了一行字";
            Task turn = w.NavigateAsync(Jan1);
            await Task.WhenAll(ongoing,turn);
            That(book.Open(Jan2.Date).Text == "保存过程中又打了一行字" && w.Current.Day == Jan1 &&
                 w.Editor.Text == FixtureText,"serialize additional typing and turn");
            Click(w.DayAfter); await Done();
            w.Editor.Text = "先写两行\r\n再补一行";
            Click(w.DayBefore); await Done();
            That(book.Open(Jan2.Date).Text.EndsWith("一行") && w.TimeLabel.Text=="00:20","immediate turnover persists latest");
            Click(w.BookButton);
            Snap(w,folder,"file-menu");
            Click(ByText(w,"重命名此篇"));
            w.UpdateLayout();
            var nameEditor = FirstChild<TextBox>(w.DialogBody)!;
            nameEditor.Text = "跨年日记";
            Click(ByText(w,"重命名")); await Done();
            That(book.Open(Jan1).FileName=="跨年日记.dayJournal","renamed archive via dialog");
            Click(w.BookButton);
            Click(ByText(w,"搜索日记"));
            await WaitUntil(() => !w.Busy && w.Veil.IsVisible,"search dialog");
            FirstChild<TextBox>(w.DialogBody)!.Text = "补一行";
            await WaitUntil(() => FirstChild<TextBlock>(w.DialogBody,t => t.Text=="1 条结果") != null,"search result");
            Snap(w,folder,"search");
            Click(ByText(w,Jan2.Date.PageLabel())); await Done();
            That(w.Current.Day == Jan2.Date,"open search result");
            Click(w.BookButton);
            Click(ByText(w,"书写偏好"));
            Snap(w,folder,"settings");
            TestTransparency("settings");
            Click(ByText(w,"雅黑")); Click(ByText(w,"+")); Click(ByText(w,"完成"));
            That(w.Editor.FontSize==24 && Preferences.Load(book.StatePath).ChineseFont==1,"font preference saved");
            w.Editor.Text=string.Join("\r\n",Enumerable.Range(1,90).Select(i => i+" · 一整页的中文，ABCD 和 12345。"));
            w.Editor.CaretIndex=w.Editor.Text.Length;
            w.Editor.ScrollToEnd();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
            Snap(w,folder,"long");
            That(w.Editor.VerticalOffset > 0 && Math.Abs(w.Lines.Offset - w.Editor.VerticalOffset)<1.5,"rules follow vertical scrolling");
            await w.NavigateAsync(Jan1.Step(5));
            That(w.Editor.Text == "" && w.Editor.VerticalOffset==0,"reset long-page viewport on blank date");
            Click(w.PageDate);
            w.UpdateLayout();
            var input = FirstChild<TextBox>(w.DialogBody)!;
            input.Text="2026-02-29";
            Click(ByText(w,"翻到这一天"));
            That(w.Veil.IsVisible,"invalid date keeps dialog");
            input.Text="2024-2-29";
            Click(ByText(w,"翻到这一天"));
            await Done();
            That(w.Current.Day.Key()=="2024-02-29","jump to leap date");
            var fixtureFolder=Path.Combine(book.StatePath,"fixtures");
            Directory.CreateDirectory(fixtureFolder);
            var pngs=Enumerable.Range(0,4).Select(i=>Path.Combine(fixtureFolder,"file"+i+".png")).ToArray();
            for (int i=0;i<pngs.Length;i++) Png(Pattern(i%3),pngs[i]);
            await w.AddFiles(pngs);
            That(w.Current.Photos.Count==4 && w.Cards.Children.Count==1 && w.BackPhotos.IsEnabled && !w.NextPhotos.IsEnabled,"multi import and gallery paging");
            Click(w.BackPhotos);
            await WaitUntil(()=>w.Cards.Children.Count==3,"first gallery group");
            Click((Button)w.Cards.Children[0]);
            await WaitUntil(()=>w.FullImage.Source!=null,"first large photo");
            Click(w.RemoveImage);
            Click(ByText(w,"移除"));
            await Done();
            That(w.Current.Photos.Count==3 && w.Cards.Children.Count==3 && File.Exists(pngs[0]),"remove photo keeps original disk file");
            Click(w.BookButton);
            Click(ByText(w,"恢复上一版"));Click(ByText(w,"恢复"));await Done();
            That(w.Current.Photos.Count==4 && w.GalleryNav.IsVisible,"restore previous archive including images");
            await w.NavigateAsync(Jan2.Date);
            w.Editor.Text = "关窗前最后一笔";
            return "ok";
        }

        public static string Acceptance(string root)
        {
            Report.Clear();
            InWindow(root,false,async (w,book,folder) =>
            {
                That(!w.Turns.Running && w.Motion.Children.Count==0 && w.Spread.Opacity==1,
                    "opening animation released");
                // Replay the cover over a loaded page. Send the real routed key event
                // as soon as the cover is on the 3D stage, before the flyleaf turns.
                w.Turns.PrepareCover();
                var opening = w.Turns.OpenAsync();
                await WaitUntil(()=>w.Motion.Children.OfType<Viewport3D>().Any(),"cover lifting");
                That(w.Spread.Opacity==0 && !w.Bookmarks.IsVisible && w.Turns.Running,
                    "moving cover hides the diary and both controls");
                var escape = new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),
                    Environment.TickCount,Key.Escape) { RoutedEvent=Keyboard.PreviewKeyDownEvent };
                w.RaiseEvent(escape);
                await opening;
                That(escape.Handled && !w.Turns.Running && w.Motion.Children.Count==0 &&
                    w.Spread.Opacity==1 && w.Ribbon.IsVisible && w.CloseButton.IsVisible &&
                    w.PageBox.IsHitTestVisible && w.Current.Day==Jan2.Date,
                    "Escape skips the turning cover and restores the selected page and bookmarks");
                int start = w.Turns.RenderedFrames;
                await w.NavigateAsync(Jan1);
                That(!SystemParameters.ClientAreaAnimation || w.Turns.RenderedFrames > start,
                    "actual render events for previous day");
                That(Enumerable.Range(-10,21).All(days => PageTurn.SheetCount(days)==Math.Abs(days)),
                    "exact sheet count for each direction, zero through ten");
                That(new[]{11,19,20,36,366,3652058}.All(days =>
                    PageTurn.SheetCount(days)==10 && PageTurn.SheetCount(-days)==10),
                    "all larger jumps capped at ten in both directions");
                string middle = Path.Combine(book.DirectoryPath,book.Open(Jan1.AddDays(4)).FileName!);
                using (var locked=File.Open(middle,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                {
                    int before = w.Turns.RenderedFrames;
                    await w.NavigateAsync(Jan1.AddDays(19));
                    That(w.Current.Day==Jan1.AddDays(19) && !w.Turns.Running && w.Motion.Children.Count==0 &&
                        (!SystemParameters.ClientAreaAnimation || w.Turns.RenderedFrames>before+2),
                        "long jump with a locked intermediate diary");
                    await w.NavigateAsync(Jan1);
                That(w.Current.Day==Jan1 && w.Editor.Text==FixtureText && w.Motion.Children.Count==0,
                        "long reverse jump restores original page");
                }
                var series = w.NavigateAsync(Jan1.AddDays(19));
                await WaitUntil(()=>!w.Busy || w.Turns.Running,"cascade active");
                if (w.Turns.Running)
                {
                    await Task.Delay(240);
                    w.Turns.Skip();
                }
                await series;
                That(!w.Busy && w.Current.Day == Jan1.AddDays(19) && w.Motion.Children.Count==0 &&
                    w.PageBox.IsHitTestVisible,"skip mid-cascade clears layers and enables editing");
                await w.NavigateAsync(Jan1);
                var nav = w.NavigateAsync(Jan1.AddDays(1));
                await WaitUntil(()=>!w.Busy || w.Turns.Running,"forward turn active");
                w.Turns.Skip();
                await nav;
                That(w.Current.Day==Jan2.Date && !w.Turns.Running && w.Motion.Children.Count==0 && w.PageBox.IsHitTestVisible,"skip forwards safely");
                await w.NavigateAsync(Jan1);
                w.Editor.Text="unsaved on purpose";
                string path=Path.Combine(book.DirectoryPath,w.Current.FileName!);
                byte[] original=File.ReadAllBytes(path);
                File.WriteAllText(path,"externally modified");
                await w.NavigateAsync(Jan2.Date);
                That(w.Current.Day == Jan1 && w.Editor.Text=="unsaved on purpose" &&
                    w.StateButton.Content as string=="保存失败" && File.ReadAllText(path)=="externally modified","write failure blocks navigation");
                Click(w.CloseButton);
                await WaitUntil(() => w.Veil.IsVisible,"close with an outstanding write conflict");
                That(w.DialogTitle.Text=="本页还未保存" && w.Editor.Text=="unsaved on purpose" &&
                    File.ReadAllText(path)=="externally modified","close bookmark never discards a failed save");
                Click(ByText(w,"继续编辑"));
                Click(w.BookButton);
                Click(ByText(w,"导出此篇的副本"));
                await WaitUntil(()=>!w.Busy && w.Veil.IsVisible,"missing photo fallback");
                Click(ByText(w,"导出正文"));
                await WaitUntil(()=>!w.Busy && Directory.GetFiles(book.ExportPath,"*.dayJournal").Length==1,"text rescue");
                var rescued=DayArchive.Read(Directory.GetFiles(book.ExportPath,"*.dayJournal").Single());
                That(rescued.Text=="unsaved on purpose" && rescued.Photos.Count==0 && w.Current.Photos.Count==3,
                    "rescue text when originals are unreadable without altering active photos");
                File.WriteAllBytes(path,original);
                await w.NavigateAsync(Jan2.Date);
                That(book.Open(Jan1).Text=="unsaved on purpose" && w.Current.Day==Jan2.Date,"retry after file restored");
                return "ok";
            });
            return string.Join(Environment.NewLine,Report);
        }
    }
}
