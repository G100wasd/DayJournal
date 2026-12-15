using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DayJournal.Design;
using DayJournal.Storage;

namespace DayJournal.Tests
{
    public static partial class Check
    {
        private static void Compose(TextBox editor, string str)
        {
            var comp = new TextComposition(InputManager.Current,editor,str);
            var input = new TextCompositionEventArgs(Keyboard.PrimaryDevice,comp)
                { RoutedEvent=TextCompositionManager.TextInputEvent, Source=editor };
            editor.RaiseEvent(input);
        }

        public static string Midnight(string root)
        {
            Report.Clear();
            var now=Jan2.AddMinutes(-21); // 23:59 local time
            InWindow(root,true,async (w,book,folder) =>
            {
                That(w.Current.Day == Jan1 && w.TimeLabel.Text == "23:59" && w.StampDate.Text == "JAN 01",
                    "local time before midnight");
                now=Jan2;
                w.UpdateClock();
                That(w.Current.Day == Jan1 && w.DayLabel.Text == Jan1.PageLabel() &&
                    w.TimeLabel.Text == "00:20" && w.StampDate.Text == "JAN 02", "midnight keeps original page and updates clock");
                Compose(w.Editor,"零点之后再补一笔。");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                That(w.Editor.Text=="零点之后再补一笔。" && !w.Hint.IsVisible,"WPF Chinese text composition routed to editor");
                Click(w.Ribbon);
                await WaitUntil(()=>w.Current.SavedAt==Jan2, "ribbon save");
                var page=book.Open(Jan1);
                That(page.Day == Jan1 && page.CreatedAt==Jan2 && page.SavedAt==Jan2 && !book.Has(Jan2.Date),
                    "write Jan 1 at 00:20 on Jan 2");
                now=Jan2.AddMinutes(18);
                w.UpdateClock();
                That(w.TimeLabel.Text=="00:20","saved timestamp remains stable while idle");
                w.Editor.CaretIndex=w.Editor.Text.Length;
                Compose(w.Editor,"追加。");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Click(w.TodayButton);
                await WaitUntil(()=>!w.Busy,"today");
                page=book.Open(Jan1);
                That(w.Current.Day==Jan2.Date && w.Editor.Text.Length==0 && w.Hint.IsVisible,"today turns only when asked");
                That(page.Text.EndsWith("追加。") && page.SavedAt==now && page.CreatedAt==Jan2,"later save retains creation time");
                var selected=w.Dates.Children.OfType<DayCell>().Single(c => c.Date==Jan1);
                Click(selected);
                await WaitUntil(()=>!w.Busy,"previous day");
                That(w.TimeLabel.Text=="00:38" && w.StampDate.Text=="JAN 02" && w.DayLabel.Text==Jan1.PageLabel(),
                    "round trip header and footer");
                w.Editor.Text="";
                That(w.Hint.IsVisible,"placeholder after clearing body");
                w.Editor.Undo();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                w.Width=w.MinWidth; w.Height=w.MinHeight;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                w.UpdateLayout();
                var corner=w.ResizeGrip.TranslatePoint(new Point(18,18),w.Frame);
                var target=w.Frame.InputHitTest(corner) as DependencyObject;
                That(target != null && (target==w.ResizeGrip || w.ResizeGrip.IsAncestorOf(target)),
                    "resize grip hit area on transparent window");
                foreach (var control in new[]{w.Ribbon,w.CloseButton,w.BookButton})
                {
                    var center=control.TranslatePoint(new Point(control.ActualWidth/2,control.ActualHeight/2),w.Frame);
                    var hit=w.Frame.InputHitTest(center) as DependencyObject;
                    That(hit != null && (hit==control || control.IsAncestorOf(hit)),
                        "minimum window size hit test for " + control.Name);
                }
                Click(w.BookButton);
                Click(ByText(w,"书写偏好"));
                w.UpdateLayout();
                That(w.Dialog.ActualHeight < w.Veil.ActualHeight,"small window fits settings");
                Click(w.DialogClose);
                return "ok";
            },now:()=>now,seed:false);
            return string.Join(Environment.NewLine,Report);
        }

        public static string Import(string root)
        {
            Report.Clear();
            InWindow(root,false,async (w,book,folder) =>
            {
                string input=Path.Combine(Path.GetDirectoryName(book.DirectoryPath)!,"导入 测试.dayJournal");
                That(w.Current.Day==Jan1 && w.Current.Text==FixtureText &&
                    w.Cards.Children.Count==3,"external archive opens expected page with three photographs");
                Click(w.MonthBefore);
                w.UpdateLayout();
                Snap(w,folder,"two-digit-month");
                That(w.PickMonth.TranslatePoint(new Point(w.PickMonth.ActualWidth,0),w.Calendar).X <
                    w.TodayButton.TranslatePoint(new Point(),w.Calendar).X,
                    "two-digit month clears calendar actions");
                Click(w.MonthAfter);
                w.Editor.Text="导入之后保存";
                await w.SaveAsync();
                That(book.Open(Jan1).Text==w.Editor.Text,"edits are saved to the local notebook");
                That(DayArchive.Read(input).Text==FixtureText,"editing an imported entry preserves the original");
                return "ok";
            },openPhotoPage:true);
            return string.Join(Environment.NewLine,Report);
        }
    }
}
