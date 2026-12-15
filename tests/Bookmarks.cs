using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using DayJournal.Design;

namespace DayJournal.Tests
{
    public static partial class Check
    {
        public static string Bookmarks(string root)
        {
            Report.Clear();
            InWindow(root,false,async (w,book,folder) =>
            {
                var slide = (TranslateTransform)w.Bookmarks.RenderTransform;
                bool Ready() => !w.Turns.Running && !w.Busy && w.PageBox.IsHitTestVisible &&
                    w.Motion.Children.Count == 0 && w.Bookmarks.IsVisible && slide.Y==0;
                That(Ready(),"bookmarks inserted and interactive after opening");
                var scene = PageTurn.Raster(w.Scene,1240,780);
                var paper = w.Turns.Capture();
                bool Yellow(BitmapSource source,Button button)
                {
                    var point = button.TranslatePoint(new Point(10,20),w.Scene);
                    byte[] p = new byte[4];
                    source.CopyPixels(new Int32Rect((int)(point.X*source.PixelWidth/1240),
                        (int)(point.Y*source.PixelHeight/780),1,1),p,4,0);
                    return p[2]>210 && p[1]>140 && p[0]<110 && p[3]==255;
                }
                That(Yellow(scene,w.Ribbon) && Yellow(scene,w.CloseButton) &&
                    !Yellow(paper,w.Ribbon) && !Yellow(paper,w.CloseButton),
                    "both bookmarks visible in the window and absent from the page texture");
                int initialFrames=w.Turns.RenderedFrames;
                await w.NavigateAsync(w.Current.Day);
                That(Ready() && initialFrames==w.Turns.RenderedFrames,"same-day selection leaves bookmarks still");
                if (!SystemParameters.ClientAreaAnimation)
                {
                    Report.Add("System animations disabled. Skipping frame observations.");
                    return "";
                }

                // Count distinct meshes actually shown by WPF, independently of the page-count helper.
                async Task Trace(int days,int expected)
                {
                    var day=w.Current.Day.AddDays(days);
                    var leaves=new HashSet<GeometryModel3D>();
                    bool withdrew=false, inserted=false, ordered=true, hidden=true;
                    void Observe(object? sender,EventArgs args)
                    {
                        if (!w.Turns.Running) return;
                        var viewport = w.Motion.Children.OfType<Viewport3D>().FirstOrDefault();
                        if (viewport != null)
                        {
                            ordered &= withdrew && !inserted;
                            hidden &= !w.Ribbon.IsVisible && !w.CloseButton.IsVisible && slide.Y <= -w.Bookmarks.Height;
                            var models = (Model3DGroup)((ModelVisual3D)viewport.Children[0]).Content;
                            foreach (var model in models.Children.OfType<GeometryModel3D>()) leaves.Add(model);
                        }
                        else if (slide.Y<0 && w.Bookmarks.IsVisible)
                        {
                            if (w.Motion.IsVisible) { withdrew=true; ordered &= leaves.Count==0; }
                            else { inserted=true; ordered &= leaves.Count==expected; }
                        }
                    }
                    CompositionTarget.Rendering += Observe;
                    try { await w.NavigateAsync(day); }
                    finally { CompositionTarget.Rendering -= Observe; }
                    string label = days+" day change";
                    That(leaves.Count==expected && w.Current.Day==day,label+" displayed "+leaves.Count+
                        (leaves.Count==1 ? " sheet" : " sheets"));
                    That(withdrew && ordered && hidden && inserted && Ready(),
                        label+" retract, turn without bookmarks, then reinsert after landing");
                }
                await Trace(-1,1);
                await Trace(3,3);
                await Trace(10,10);
                await Trace(-13,10);
                await Trace(19,10);

                var next=w.Current.Day.AddDays(-3);
                var moving=w.NavigateAsync(next);
                await WaitUntil(()=>w.Turns.Running && !w.Motion.IsVisible && slide.Y<0,"reinsertion started");
                w.Turns.Skip();
                await moving;
                That(Ready() && w.Current.Day==next,"skip during insertion returns to the settled position");
                var reverse=w.NavigateAsync(Jan1);
                await WaitUntil(()=>w.Motion.Children.OfType<Viewport3D>().Any(),"pages in flight");
                w.WindowState=WindowState.Minimized;
                await reverse;
                w.WindowState=WindowState.Normal;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                That(Ready() && w.Current.Day==Jan1,"minimizing mid-turn restores both controls and the target page");
                int end=w.Turns.RenderedFrames;
                await Task.Delay(150);
                That(end==w.Turns.RenderedFrames,"no animation clock left running");
                return "";
            });
            return string.Join(Environment.NewLine,Report);
        }
    }
}
