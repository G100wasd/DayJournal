using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DayJournal.Design;

namespace DayJournal.Tests
{
    public static partial class Check
    {
        // Synthetic desktop behind a captured WPF alpha surface. This drawing is never
        // referenced from the journal application and no part of the user's screen is captured.
        private static BitmapSource Backdrop()
        {
            var art = new DrawingVisual();
            using (var d=art.RenderOpen())
            {
                d.Box(Ink.Fade(true,(0,"334458"),(.33,"83949F"),(.58,"ECD2A6"),(1,"E2BE7D")),null,0,0,1440,960);
                var sun = new Point(1140,420);
                d.DrawEllipse(new RadialGradientBrush(Ink.ColorOf("C5FFE4AA"),Ink.ColorOf("00FFEEC1")),null,sun,500,490);
                d.DrawEllipse(Ink.Brush("FFEECD"),null,sun,91,91);
                var rand=new Random(26);
                for (int i=0;i<98;i++)
                {
                    double radius=.2 + 1.4*rand.NextDouble();
                    d.DrawEllipse(Ink.Brush("8BFFF5E6"),null,new Point(rand.Next(1440),rand.Next(265)),radius,radius);
                }
                for(int i=0;i<30;i++)
                {
                    int y=rand.Next(205,525);
                    d.DrawEllipse(Ink.Brush("26FFF2D6"),null,new Point(rand.Next(1440),y),rand.Next(12,420),rand.Next(2,9));
                }
                string[] hills={"9B9991","748E90","506F79","385661","263F4D","192F3C"};
                for(int j=0;j<hills.Length;j++)
                {
                    var range = new StreamGeometry();
                    using (var path=range.Open())
                    {
                        path.BeginFigure(new Point(0,960),true,true);
                        for (int x=0;x<=1440;x+=3)
                        {
                            double mid = 512+j*66;
                            double y=mid+59*Math.Sin(x*.007+j*1.6)+37*Math.Sin(x*.014+j*.8)+
                                7*Math.Cos(x*.04+j)+rand.NextDouble()*4;
                            path.LineTo(new Point(x,y),true,false);
                        }
                        path.LineTo(new Point(1440,960),true,false);
                    }
                    d.DrawGeometry(Ink.Brush(hills[j]),null,range);
                }
                d.Box(Ink.Grain(11,624),null,0,0,1440,960);
            }
            return PageTurn.Raster(art,1440,960);
        }

        private static void DesktopStill(JournalWindow w, string folder)
        {
            w.UpdateLayout();
            var frame = new DrawingVisual();
            using (var d=frame.RenderOpen())
            {
                d.DrawImage(Backdrop(),new Rect(0,0,1440,960));
                int width=(int)Math.Ceiling(w.Frame.ActualWidth),height=(int)Math.Ceiling(w.Frame.ActualHeight);
                d.DrawImage(PageTurn.Raster(w.Frame,width,height),new Rect((1440-width)/2,(960-height)/2,width,height));
            }
            Png(PageTurn.Raster(frame,1440,960),Path.Combine(folder,"desktop-open.png"));
        }
    }
}
