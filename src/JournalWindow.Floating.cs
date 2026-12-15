using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.InteropServices;

namespace DayJournal
{
    public partial class JournalWindow
    {
        private Point _resizeOrigin;
        private Size _resizeSize;
        private double SideMargins => PageBox.Margin.Left + PageBox.Margin.Right;
        private double EndMargins => PageBox.Margin.Top + PageBox.Margin.Bottom;
        private const double BookRatio = Design.SpreadArt.W / Design.SpreadArt.H;

        private void ToggleSize() =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        private void WireTransparentWindow()
        {
            SourceInitialized += (_,__) =>
                (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(ConstrainToWorkArea);
            SizeChanged += (_,__) => LayoutFloatingWindow();
            Stamp.MouseLeftButtonDown += DragNotebook;
            PaperSurface.MouseLeftButtonDown += DragNotebook;
            ResizeGrip.DragStarted += (_,__) =>
            {
                _resizeOrigin=Mouse.GetPosition(this);
                _resizeSize=new Size(ActualWidth,ActualHeight);
            };
            ResizeGrip.DragDelta += (_,__) =>
            {
                if (WindowState != WindowState.Normal) return;
                var delta = Mouse.GetPosition(this)-_resizeOrigin;
                double difference = Math.Abs(delta.X) > Math.Abs(delta.Y*BookRatio) ? delta.X : delta.Y*BookRatio;
                double bookWidth = Math.Max(Math.Max(MinWidth-SideMargins,(MinHeight-EndMargins)*BookRatio),
                    Math.Min(_resizeSize.Width-SideMargins,(_resizeSize.Height-EndMargins)*BookRatio) + difference);
                Width = bookWidth+SideMargins;
                Height = bookWidth/BookRatio+EndMargins;
            };
        }

        private void LayoutFloatingWindow()
        {
            if (ActualWidth < 1 || ActualHeight < 1 || WindowState == WindowState.Minimized) return;
            // Keep dialogs within the book, including on portrait and ultrawide screens.
            Frame.MaxHeight = Math.Max(1, (ActualWidth-SideMargins)/BookRatio+EndMargins);
            DialogScroller.MaxHeight = Math.Max(160,Math.Min(ActualHeight,Frame.MaxHeight)-152);
        }

        private void DragNotebook(object sender, MouseButtonEventArgs e)
        {
            if (e.Handled || e.ChangedButton != MouseButton.Left || e.LeftButton != MouseButtonState.Pressed) return;
            e.Handled = true;
            if (e.ClickCount == 2) { ToggleSize(); return; }
            if (WindowState == WindowState.Maximized)
            {
                var p = e.GetPosition(this);
                var screen = PointToScreen(p);
                var source = PresentationSource.FromVisual(this);
                var point = source.CompositionTarget.TransformFromDevice.Transform(screen);
                double fx = p.X/ActualWidth, fy = p.Y/ActualHeight;
                WindowState = WindowState.Normal;
                Left = point.X - Width * fx; Top = point.Y - Height * fy;
            }
            if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove();
        }

        // A borderless, per-pixel-alpha HWND otherwise maximizes over the taskbar.
        private static IntPtr ConstrainToWorkArea(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WmGetMinMaxInfo = 0x0024;
            if (message != WmGetMinMaxInfo) return IntPtr.Zero;
            var monitor = MonitorFromWindow(hwnd,2);
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor,ref info)) return IntPtr.Zero;
            var limits = Marshal.PtrToStructure<MinMax>(lParam);
            limits.Position.X = info.Work.Left - info.Screen.Left;
            limits.Position.Y = info.Work.Top - info.Screen.Top;
            limits.Size.X = info.Work.Right-info.Work.Left;
            limits.Size.Y = info.Work.Bottom-info.Work.Top;
            Marshal.StructureToPtr(limits,lParam,false);
            handled = true;
            return IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)] private struct Coords { public int X,Y; }
        [StructLayout(LayoutKind.Sequential)] private struct Area { public int Left,Top,Right,Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Area Screen,Work; public uint Flags; }
        [StructLayout(LayoutKind.Sequential)] private struct MinMax { public Coords Reserved,Size,Position,Minimum,Maximum; }
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll",CharSet=CharSet.Auto)] [return:MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
    }
}
