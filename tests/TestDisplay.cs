using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using DayJournal.Storage;
using Screen = System.Windows.Forms.Screen;

namespace DayJournal.Tests
{
    public static partial class Check
    {
        public static int MonitorNumber { get; set; }
        private const int StyleIndex=-20, PassiveStyle=0x08000000|0x20|0x80;
        [StructLayout(LayoutKind.Sequential)] private struct WindowArea { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr hwnd,int index);
        [DllImport("user32.dll")] private static extern int SetWindowLongW(IntPtr hwnd,int index,int value);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd,out WindowArea rect);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

        private static Screen RequestedScreen() =>
            Screen.AllScreens.FirstOrDefault(s => s.DeviceName==@"\\.\DISPLAY"+MonitorNumber)
            ?? throw new InvalidOperationException("The selected test display is not connected. No fallback.");

        // Only for a window created by this test runner. Prepare and verify the
        // hidden handle before Show. The production EXE has no monitor override.
        private static void PlaceOnTestDisplay(JournalWindow w)
        {
            var bounds=RequestedScreen().WorkingArea;
            w.WindowStartupLocation=WindowStartupLocation.Manual;
            w.ShowActivated=false;
            w.ShowInTaskbar=false;
            w.PreviewGotKeyboardFocus+=(_,e)=>e.Handled=true;
            w.Activated+=(_,__)=>throw new InvalidOperationException("Unexpected test activation.");
            var hwnd=new WindowInteropHelper(w).EnsureHandle();
            SetWindowLongW(hwnd,StyleIndex,GetWindowLongW(hwnd,StyleIndex)|PassiveStyle);
            var scale=HwndSource.FromHwnd(hwnd).CompositionTarget.TransformToDevice;
            w.MaxWidth=Math.Floor((bounds.Width-60)/scale.M11);
            w.MaxHeight=Math.Floor((bounds.Height-60)/scale.M22);
            if (w.MaxWidth<w.MinWidth || w.MaxHeight<w.MinHeight)
                throw new InvalidOperationException("Insufficient space for the notebook on the selected screen.");
            w.Width=Math.Min(1040,w.MaxWidth);
            w.Height=Math.Min(29+(w.Width-42)*780/1240,w.MaxHeight);
            int width=(int)Math.Round(w.Width*scale.M11),height=(int)Math.Round(w.Height*scale.M22);
            int x=bounds.Left+(bounds.Width-width)/2, y=bounds.Top+(bounds.Height-height)/2;
            w.Left=x/scale.M11;
            w.Top=y/scale.M22;
            // BOTTOM, NOACTIVATE, FRAMECHANGED, NOOWNERZORDER. Ignore mouse input.
            if (!SetWindowPos(hwnd,new IntPtr(1),x,y,width,height,0x10|0x20|0x200))
                throw new InvalidOperationException("Cannot position the passive test window.");
            VerifyTestDisplay(w);
        }

        private static void VerifyTestDisplay(JournalWindow w)
        {
            var hwnd=new WindowInteropHelper(w).Handle;
            var screen=RequestedScreen();
            var bounds=screen.WorkingArea;
            if (GetForegroundWindow()==hwnd || w.IsActive || w.IsKeyboardFocusWithin ||
                (GetWindowLongW(hwnd,StyleIndex)&PassiveStyle)!=PassiveStyle ||
                Screen.FromHandle(hwnd).DeviceName!=screen.DeviceName ||
                !GetWindowRect(hwnd,out var position) || position.Left<bounds.Left || position.Top<bounds.Top ||
                position.Right>bounds.Right || position.Bottom>bounds.Bottom)
                throw new InvalidOperationException("Test display or no-activation check failed.");
        }

        public static string Display(string root)
        {
            if (MonitorNumber<=0) throw new InvalidOperationException("Specify a test display.");
            Report.Clear();
            const string draft="屏幕测试 01 • ABC";
            const string final="屏幕测试 02 • 完成";
            That(string.Equals(typeof(Bootstrap).Assembly.Location,Path.Combine(root,"release","DayJournal.exe"),
                StringComparison.OrdinalIgnoreCase),"loaded the published DayJournal.exe");
            InWindow(root,false,async (w,book,folder)=>{
                var hwnd=new WindowInteropHelper(w).Handle;
                GetWindowRect(hwnd,out var area);
                Report.Add($"Verified {RequestedScreen().DeviceName} ({area.Left}, {area.Top}) to ({area.Right}, {area.Bottom}), no activation, click-through");
                That(w.Editor.Text==FixtureText && w.Cards.Children.Count==3 && !w.Editor.IsReadOnly,
                    "opening ends with the imported text and three photos ready");
                w.Editor.Text=draft;
                Click(w.Ribbon);
                await WaitUntil(()=>w.StateButton.Content as string=="已保存" && book.Open(Jan1).Text==draft,"first edit on photo page");
                That(book.Open(Jan1).Photos.Count==3,"first edit after startup keeps all pictures");
                VerifyTestDisplay(w);
                Click(w.DayAfter);
                await WaitUntil(()=>!w.Busy && w.Current.Day==Jan2.Date,"the next day button");
                That(w.Editor.Text.Length==0 && !w.Editor.IsReadOnly,"the next day button reaches a blank page");
                Click(w.DayBefore);
                await WaitUntil(()=>!w.Busy && w.Current.Day==Jan1,"the previous day button");
                That(w.Editor.Text==draft && !w.Editor.IsReadOnly,"the previous day button restores the saved text");
                VerifyTestDisplay(w);
                await w.NavigateAsync(Jan1.AddDays(19));
                That(w.Editor.Text.Length==0 && !w.Editor.IsReadOnly,"jump to empty page");
                VerifyTestDisplay(w);
                await w.NavigateAsync(Jan1);
                That(w.Editor.Text==draft && w.Cards.Children.Count==3,"return to edited photo page");
                w.Editor.Text=final;
                return "";
            },book=>{
                var saved=book.Open(Jan1);
                That(saved.Text==final && saved.Photos.Count==3,"close bookmark saved the final edit and preserved the pictures");
            },openPhotoPage:true,closeByBookmark:true);
            return string.Join(Environment.NewLine,Report);
        }
    }
}
