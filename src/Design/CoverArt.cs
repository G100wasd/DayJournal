using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DayJournal.Design
{
    public sealed class CoverArt : FrameworkElement
    {
        internal const string Resource = "DayJournal.Assets.Cover.png";
        // The upload is exactly 3:4. Its full face lands on integral pixels in the
        // 125% cover texture, leaving room for the binding and the exposed page edges.
        internal static readonly Rect Face = new Rect(16,8,564,752);
        internal const double TextureScale = 1.25;
        private static readonly Brush Black = Ink.Brush("101114");
        private static readonly Brush Gold = Ink.Brush("F3BD12");

        private static BitmapSource LoadFace()
        {
            using var stream = typeof(CoverArt).Assembly.GetManifestResourceStream(Resource)
                ?? throw new InvalidOperationException("缺少内嵌的日记封面。");
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = (int)(Face.Width * TextureScale);
            image.StreamSource = stream;
            image.EndInit();
            return image.Solid();
        }

        internal static void EndpaperMark(DrawingContext dc)
        {
            // Repeat the small gold seal on the flyleaf only. Nothing is drawn over the photo.
            dc.PushTransform(new TranslateTransform(910,357));
            dc.Box(Black,null,-40,-40,80,80,5);
            dc.Box(Gold,null,-24,-24,48,48);
            dc.Box(Black,null,-15,-15,30,30);
            dc.Line(new Pen(Black,1.6),-25,-25,25,25);
            dc.Line(new Pen(Black,1.6),-25,25,25,-25);
            dc.Box(Gold,null,-6,-6,12,12);
            dc.Pop();
            var title = new FormattedText("DAY JOURNAL",CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,JournalFonts.Regular,30,Black,1.0);
            dc.DrawText(title,new Point(910-title.Width/2,420));
        }

        protected override void OnRender(DrawingContext dc)
        {
            // The board reaches the 3D hinge. A transparent gap would let the
            // stationary endpaper shine through when the cover starts to lift.
            dc.Box(Black,null,0,8,SpreadArt.Spine-5,760,10);
            dc.Box(Ink.Brush("B5B5AE"),null,10,14,590,751,7);
            dc.Box(Ink.Brush("F2F0E6"),null,10,11,585,752,6);
            dc.DrawGeometry(Gold,null,Geometry.Parse("M460,758 H499 V779 L479.5,769 460,779 Z"));
            dc.Box(Black,null,0,4,584,759,8);

            // Keep the decoded bitmap local to this short-lived visual. Page turns
            // use the one frozen cover texture and never decode the PNG again.
            dc.PushClip(new RectangleGeometry(Face,3,3));
            dc.DrawImage(LoadFace(),Face);
            dc.Pop();
        }
    }

    public sealed class EmptyArt : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            double s = Math.Min(ActualWidth / 180,ActualHeight/146);
            dc.PushTransform(new ScaleTransform(s,s));
            dc.PushTransform(new RotateTransform(9,102,73));

            dc.Box(Ink.Brush("F0EDE3"),Ink.Line("CAC6BB",.8),38,22,114,99,2);
            dc.Box(Ink.Brush("CFCCC2"),null,45,28,100,78);
            dc.Pop();
            dc.PushTransform(new RotateTransform(-7,87,72));

            dc.Box(Ink.Brush("FFFEF9"),Ink.Line("D6D2C8",.8),19,21,119,105,2);
            dc.Box(Ink.Brush("E4E4DD"),null,26,28,105,80);
            dc.DrawEllipse(Ink.Sun,null,new Point(96,56),15,15);
            dc.DrawGeometry(Ink.Brush("A8A9A2"),null,Geometry.Parse("M26,82 L52,60 62,68 79,55 103,77 116,67 131,78 131,108 26,108 Z"));
            dc.DrawGeometry(Ink.Brush("636862"),null,Geometry.Parse("M26,69 L50,79 71,85 84,90 101,85 117,76 131,73 131,108 26,108 Z"));
            dc.DrawGeometry(Ink.Brush("393C39"),null,Geometry.Parse("M26,83 Q59,81 81,99 Q111,86 131,89 L131,108 26,108 Z"));
            dc.DrawGeometry(Ink.Brush("D7D8CD"),null,Geometry.Parse("M76,95 Q86,95 92,97 Q74,98 93,100 Q113,103 77,108 L63,108 Q99,103 83,101 Q62,99 86,97 Z"));
            dc.DrawGeometry(null,Ink.Line("555955",1.1),Geometry.Parse("M45,47 q4,0 6,3 q1,-4 6,-4 M60,41 q3,0 4,2 q1,-3 5,-3"));

            dc.PushTransform(new RotateTransform(4,77,23));
            dc.Box(Ink.Brush("B9F4C447"),null,53,11,53,20);

            dc.Pop(); dc.Pop();
            Ink.Star(dc,155,30,7,Ink.Graphite);
            Ink.Star(dc,164,42,3.5,Ink.Graphite);
            dc.Pop();
        }
    }
}
