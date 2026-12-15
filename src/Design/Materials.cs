using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DayJournal.Design
{
    internal static class Ink
    {
        public static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString("#" + hex);
        public static T Solid<T>(this T value) where T : Freezable { value.Freeze(); return value; }
        public static SolidColorBrush Brush(string hex) => new SolidColorBrush(ColorOf(hex)).Solid();
        public static Pen Line(string hex, double width = 1) => new Pen(Brush(hex), width).Solid();

        public static LinearGradientBrush Fade(bool vertical, params (double at, string hex)[] stops)
        {
            var result = new LinearGradientBrush { StartPoint = new Point(), EndPoint = vertical ? new Point(0, 1) : new Point(1, 0) };
            foreach (var stop in stops) result.GradientStops.Add(new GradientStop(ColorOf(stop.hex), stop.at));
            return result.Solid();
        }

        public static Brush Grain(int range, int seed, int size = 132)
        {
            var rng = new Random(seed);
            byte[] bytes = new byte[size * size * 4];
            for (int i = 0; i < bytes.Length; i += 4)
            {
                byte alpha = (byte)rng.Next(range);
                bytes[i] = bytes[i+1] = bytes[i+2] = rng.Next(2) == 0 ? alpha : (byte)0;
                bytes[i+3] = alpha;
            }
            var tile = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, bytes, size * 4).Solid();
            return new ImageBrush(tile) { ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, size, size), TileMode = TileMode.Tile }.Solid();
        }

        public static void Line(this DrawingContext dc, Pen pen, double x, double y, double x2, double y2)
            => dc.DrawLine(pen, new Point(x, y), new Point(x2, y2));
        public static void Box(this DrawingContext dc, Brush? fill, Pen? pen, double x, double y, double w, double h, double radius = 0) =>
            dc.DrawRoundedRectangle(fill, pen, new Rect(x,y,w,h), radius, radius);

        public static readonly Brush Sun = Brush("F1BC24");
        public static readonly Brush Graphite = Brush("282825");

        public static void Star(DrawingContext dc, double x, double y, double r, Brush brush)
        {
            var geometry = new StreamGeometry();
            using (var c = geometry.Open())
            {
                c.BeginFigure(new Point(x, y-r), true, true);
                c.QuadraticBezierTo(new Point(x+.1*r, y-.08*r), new Point(x+r*.78,y), true, false);
                c.QuadraticBezierTo(new Point(x+.1*r, y+.08*r), new Point(x, y+r), true, false);
                c.QuadraticBezierTo(new Point(x-.1*r, y+.08*r), new Point(x-r*.78,y), true, false);
                c.QuadraticBezierTo(new Point(x-.1*r, y-.08*r), new Point(x, y-r), true, false);
            }
            dc.DrawGeometry(brush, null, geometry.Solid());
        }

    }

    // All dimensions below are design-space DIPs. The Viewbox scales the whole physical spread.
    public sealed class SpreadArt : FrameworkElement
    {
        public const double W = 1240, H = 780, Spine = W/2, PaperTop = 24, PaperBottom = 738, PaperLeft = 35;
        private static Geometry Sheet(bool left, double dx, double dy, double baseline)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                double far = PaperLeft - dx;
                double top = PaperTop + dy;
                double bottom = PaperBottom + baseline;
                c.BeginFigure(new Point(Spine,top+6), true, true);
                c.BezierTo(new Point(Spine-55,top-2),new Point(Spine-88,top),new Point(Spine-148,top),true,true);
                c.LineTo(new Point(far+23,top),true,true);
                c.QuadraticBezierTo(new Point(far,top),new Point(far,top+23),true,true);
                c.LineTo(new Point(far,bottom-23),true,true);
                c.QuadraticBezierTo(new Point(far,bottom),new Point(far+23,bottom),true,true);
                c.LineTo(new Point(Spine-138,bottom),true,true);
                c.BezierTo(new Point(Spine-64,bottom),new Point(Spine-52,bottom-3),new Point(Spine,bottom+6),true,true);
            }
            if (!left) g.Transform = new ScaleTransform(-1, 1, Spine, 0);
            return g.Solid();
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.Box(Ink.Brush("242424"), null, 5, 8, W-10, 754, 26);
            foreach (bool left in new[]{ true, false })
            {
                dc.DrawGeometry(Ink.Brush("D8D8D3"), null, Sheet(left, 6, 4, 5));
                var top = Sheet(left,0,0,0);
                dc.DrawGeometry(Ink.Brush(left ? "F4F4F1" : "FDFDFB"),null,top);
            }
            dc.Line(Ink.Line("D9D9D4",1.4),Spine,30,Spine,743);
        }
    }
}
