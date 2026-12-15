using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace DayJournal.Design
{
    // Temporary, two-sided 3-D leaf. No CompositionTarget subscription survives the transition.
    internal sealed class PageTurn
    {
        private const double W = SpreadArt.W, H = SpreadArt.H, Mid = W/2;
        private readonly Canvas _stage;
        private readonly FrameworkElement _spread;
        private readonly FrameworkElement _bookmarks;
        private readonly TranslateTransform _slide = new TranslateTransform();
        private Action? _skip;
        private bool _skipped;
        private const int Columns = 32;
        private const int Rows = 5;
        // Keep projected corners inside the transparent viewport at the top of the arc.
        private const double PaperDistance = 8000;
        private const double CoverDistance = 12800;
        private MeshGeometry3D? _mesh;
        private GeometryModel3D? _page;
        private readonly TranslateTransform _center = new TranslateTransform();
        private readonly Border _shadow = new Border { IsHitTestVisible = false };
        private Viewport3D? _viewport;
        private BitmapSource? _cover;
        private RenderTargetBitmap? _first, _second;
        private readonly DispatcherTimer _retire;
        internal int RenderedFrames { get; private set; }
        internal bool Running { get; private set; }

        public PageTurn(Canvas stage, FrameworkElement spread, FrameworkElement bookmarks)
        {
            _stage = stage;
            _spread = spread;
            _bookmarks = bookmarks;
            _bookmarks.RenderTransform = _slide;
            _stage.RenderTransform = _center;
            _retire = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(12) };
            _retire.Tick += (_,__) =>
            {
                _retire.Stop();
                _first = _second = null;
            };
        }

        public void Skip()
        {
            _skipped = true;
            _skip?.Invoke();
        }

        internal static BitmapSource Raster(Visual visual, int width = (int)W, int height = (int)H, double scale = 1)
        {
            var target = new RenderTargetBitmap((int)Math.Round(width*scale),(int)Math.Round(height*scale),
                96*scale,96*scale,PixelFormats.Pbgra32);
            target.Render(visual);
            return target.Solid();
        }

        public BitmapSource Capture(bool destination = false)
        {
            _retire.Stop();
            _spread.UpdateLayout();
            // Reuse two bounded native WIC buffers while browsing. Releasing each one and
            // waiting for Gen 2 finalization would allocate a new pair on every page turn.
            ref RenderTargetBitmap? buffer = ref (destination ? ref _second : ref _first);
            double scale = Math.Min(1, Math.Max(.72, _stage.Parent is Grid grid &&
                grid.Parent is Viewbox box ? box.ActualHeight / H : 1));
            int width = (int)Math.Round(W*scale), height = (int)Math.Round(H*scale);
            if (buffer == null || buffer.IsFrozen || buffer.PixelWidth != width || buffer.PixelHeight != height)
                buffer = new RenderTargetBitmap(width,height,96*width/W,96*height/H,PixelFormats.Pbgra32);
            else buffer.Clear();
            buffer.Render(_spread);
            return buffer;
        }

        internal static BitmapSource Cover()
        {
            var art = new CoverArt { Width = Mid, Height = H };
            art.Measure(new Size(Mid,H));
            art.Arrange(new Rect(0,0,Mid,H));
            art.UpdateLayout();
            return Raster(art, (int)Mid, (int)H, CoverArt.TextureScale);
        }

        internal static BitmapSource Endpapers()
        {
            var paper = new SpreadArt { Width = W, Height = H };
            paper.Measure(new Size(W,H));
            paper.Arrange(new Rect(0,0,W,H));
            var sketch = new DrawingVisual();
            using (var dc = sketch.RenderOpen())
            {
                dc.DrawRectangle(new VisualBrush(paper), null, VisualTreeHelper.GetDescendantBounds(paper));
                CoverArt.EndpaperMark(dc);
            }
            return Raster(sketch);
        }

        private static Brush Slice(BitmapSource source, double x, double y, double width, double height, bool flip = false)
        {
            var brush = new ImageBrush(source)
            {
                ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(x,y,width,height),
                Stretch = Stretch.Fill, TileMode = TileMode.None
            };
            if (flip) brush.RelativeTransform = new ScaleTransform(-1,1,.5,.5);
            return source.IsFrozen ? brush.Solid() : brush;
        }

        private Border Still(BitmapSource snap, double x, double width)
        {
            var panel = new Border { Background = Slice(snap,x,0,width,H), Width = width, Height = H };
            Canvas.SetLeft(panel,x);
            _stage.Children.Add(panel);
            return panel;
        }

        private static Material Surface(Brush image)
        {
            // Soft ambient and directional light retains readable ink on both sides.
            return new DiffuseMaterial(image);
        }

        private void CreateLeaf(Brush recto, Brush verso, double distance = PaperDistance)
        {
            _mesh = new MeshGeometry3D();
            var uv = new PointCollection();
            var triangles = new Int32Collection();
            for (int j=0; j<=Rows; j++)
            for (int i=0; i<=Columns; i++)
            {
                uv.Add(new Point((double)i/Columns, (double)j/Rows));
                if (i == Columns || j == Rows) continue;
                int a = j*(Columns+1)+i, b = a+Columns+1;
                triangles.Add(a); triangles.Add(b); triangles.Add(a+1);
                triangles.Add(a+1); triangles.Add(b); triangles.Add(b+1);
            }
            _mesh.TextureCoordinates = uv.Solid();
            _mesh.TriangleIndices = triangles.Solid();
            _page = new GeometryModel3D(_mesh, Surface(recto)) { BackMaterial = Surface(verso) };
            var group = new Model3DGroup();
            group.Children.Add(new AmbientLight(Color.FromRgb(174,174,174)));
            group.Children.Add(new DirectionalLight(Color.FromRgb(84,84,84), new Vector3D(.1,.14,-1)));
            group.Children.Add(_page);
            _viewport = new Viewport3D
            {
                Width = W, Height = H, ClipToBounds = false,
                Camera = new PerspectiveCamera(new Point3D(0,0,distance), new Vector3D(0,0,-1),
                    new Vector3D(0,1,0), 2*Math.Atan(Mid/distance)*180/Math.PI)
            };
            _viewport.Children.Add(new ModelVisual3D { Content = group });
            _stage.Children.Add(_shadow);
            _stage.Children.Add(_viewport);
        }

        // Integrate a bend angle over equal sheet segments. Arc length stays constant across
        // the curl. The binding stays fixed, and the leading lower corner turns slightly first.
        private void Pose(double progress, bool forward, bool cover, MeshGeometry3D? leaf = null)
        {
            double width = cover ? Mid : Mid - SpreadArt.PaperLeft;
            double top = cover ? 0 : SpreadArt.PaperTop;
            double height = cover ? H : SpreadArt.PaperBottom - top + 6;
            double bend = Math.Sin(Math.PI * progress);
            double sign = forward ? 1 : -1;
            // Overhang the backing sheet at the binding while the face is visible.
            // Otherwise subpixel sampling of the 3D edge can expose a thin white seam.
            double spine = cover ? -2*Math.Max(0,Math.Cos(Math.PI*progress)) : 0;
            var points = new Point3DCollection((Rows+1)*(Columns+1));
            for (int j=0; j<=Rows; j++)
            {
                double v = (double)j/Rows;
                double phase = progress*Math.PI + (cover ? 0 : .20*bend*(v-.5));
                double x=0,z=0;
                for (int i=0; i<=Columns; i++)
                {
                    if (i > 0)
                    {
                        double u = (i-.5)/Columns;
                        double angle = phase + (cover ? 0 : 1.26*bend*(u-.38));
                        x += Math.Cos(angle)*width/Columns;
                        z += Math.Sin(angle)*width/Columns;
                    }
                    points.Add(new Point3D(i==0 ? spine : x*sign,H/2 - top - v*height,z));
                }
            }
            (leaf ?? _mesh!).Positions = points;
            if (leaf != null) return;
            _shadow.Width = Math.Max(1, Math.Abs(width * Math.Cos(progress*Math.PI)) + 64*bend);
            _shadow.Height = height-10;
            _shadow.Opacity = bend*.36;
            bool right = (progress < .5) == forward;
            Canvas.SetLeft(_shadow, right ? Mid : Mid-_shadow.Width);
            Canvas.SetTop(_shadow, top+4);
            _shadow.Background = right ? RightShadow : LeftShadow;
        }

        private static readonly Brush RightShadow = Ink.Fade(false,(0,"4A241B07"),(.7,"70261C0F"),(1,"001F170F"));
        private static readonly Brush LeftShadow = Ink.Fade(false,(0,"001F170F"),(.3,"70261C0F"),(1,"4A241B07"));

        private void ResetLayer()
        {
            _stage.Children.Clear();
            _mesh = null; _viewport = null; _page = null;
            _center.X = 0;
        }

        // The slot is clipped, so the two tails disappear behind the book's top edge.
        // No layout resizing, per-frame bitmap captures or opacity fades are needed.
        internal void SetBookmarkDepth(double depth)
        {
            _slide.Y = (depth-1)*_bookmarks.Height;
            _bookmarks.Visibility = depth <= 0 ? Visibility.Hidden : Visibility.Visible;
        }

        private void RevealSpread()
        {
            ResetLayer();
            _stage.Visibility = Visibility.Collapsed;
            _spread.Opacity = 1;
        }

        private async Task InsertBookmarks()
        {
            if (_skipped) return;
            RevealSpread();
            await Tween(180,SetBookmarkDepth);
        }

        internal void ShowCover(BitmapSource cover, BitmapSource endpaper, double amount)
        {
            SetBookmarkDepth(0);
            ResetLayer();
            _stage.Visibility = Visibility.Visible;
            _spread.Opacity = 0;
            if (amount < .0001)
            {
                var panel = new Border { Background = new ImageBrush(cover), Width = Mid, Height = H };
                Canvas.SetLeft(panel, Mid);
                _stage.Children.Add(panel);
            }
            else
            {
                Still(endpaper,Mid,Mid);
                CreateLeaf(new ImageBrush(cover), Slice(endpaper,0,0,Mid,H,true), CoverDistance);
                Pose(amount,true,true);
            }
            _center.X = -Mid/2 * (1-amount);
        }

        internal void ShowLeaf(BitmapSource from, BitmapSource to, bool forward, double amount)
        {
            SetBookmarkDepth(0);
            ResetLayer();
            _stage.Visibility = Visibility.Visible;
            _spread.Opacity = 1;
            Still(from,forward ? 0 : Mid,Mid);
            const double pageWidth = Mid-SpreadArt.PaperLeft;
            const double height = SpreadArt.PaperBottom-SpreadArt.PaperTop+6;
            var front = Slice(from,forward ? Mid : SpreadArt.PaperLeft,SpreadArt.PaperTop,pageWidth,height,!forward);
            var back = Slice(to,forward ? SpreadArt.PaperLeft : Mid,SpreadArt.PaperTop,pageWidth,height,forward);
            // A backward turn starts on the opposite side of the mesh.
            CreateLeaf(forward ? front : back, forward ? back : front);
            Pose(amount,forward,false);
        }

        public void Clear()
        {
            RevealSpread();
            SetBookmarkDepth(1);
            _cover = null;
            _retire.Stop();
            _retire.Start();
            _skip = null;
            Running = false;
        }

        public void PrepareCover()
        {
            Running = true;
            _skipped = false;
            _cover = Cover();
            ShowCover(_cover, _cover, 0);
        }

        public async Task OpenAsync()
        {
            try
            {
                if (_skipped) return;
                var cover = _cover ?? Cover();
                var paper = Endpapers();
                _spread.Opacity = 1;
                var target = Capture(true);
                ShowCover(cover,paper,0);
                await Tween(480, null);
                if (_skipped) return;
                ShowCover(cover,paper,.0001);
                await Tween(835,p =>
                {
                    Pose(p, true, true);
                    _center.X = -Mid/2 * (1-p);
                });
                if (_skipped) return;
                ShowLeaf(paper, target, true, 0);
                await Tween(610, p => Pose(p, true, false));
                await InsertBookmarks();
            }
            finally { Clear(); }
        }

        internal static int SheetCount(int days) => Math.Min(10,Math.Abs(days));

        public async Task TurnAsync(int days, Func<Task> bindTarget)
        {
            bool forward = days > 0;
            int count = SheetCount(days);
            if (count == 0) { await bindTarget(); return; }
            _skipped = false;
            Running = true;
            try
            {
                // Keep the original sheet still while the ribbons withdraw. Loading the
                // destination underneath it overlaps the motion without exposing a new date.
                var old = Capture();
                Still(old,0,W);
                _stage.Visibility = Visibility.Visible;
                await Task.WhenAll(bindTarget(), Tween(140, p => SetBookmarkDepth(1-p)));
                if (_skipped) return;
                var target = Capture(true);
                ShowLeaf(old,target,forward,0);
                if (count == 1)
                {
                    await Tween(425, p => Pose(p,forward,false));
                }
                else
                {
                    var pose = PrepareSeries(forward, count, out int duration);
                    await Tween(duration, pose, true);
                }
                await InsertBookmarks();
            }
            finally { Clear(); }
        }

        // Solid paper on both sides. Only the origin and destination have textures.
        internal Action<double> PrepareSeries(bool forward, int count, out int duration)
        {
            var group = (Model3DGroup)((ModelVisual3D)_viewport!.Children[0]).Content;
            var first = forward ? _page!.Material : _page!.BackMaterial;
            var last = forward ? _page!.BackMaterial : _page!.Material;
            group.Children.Remove(_page);
            _shadow.Opacity = 0;
            var recto = Ink.Fade(false,(0,"E2E2DF"),(.08,"FDFDFB"),(.989,"FDFDFB"),(1,"C2C2BD"));
            var verso = Ink.Fade(false,(0,"DFDFDA"),(.06,"F4F4F1"),(.989,"F4F4F1"),(1,"BBBCB6"));
            var frontPaper = Surface(recto);
            var backPaper = Surface(verso);
            // Cover the revealed stack until the final sheet lifts. As the first
            // sheet settles, hide the old content underneath its landing area.
            Border Stack(bool right)
            {
                var panel = new Border
                {
                    Width = Mid-SpreadArt.PaperLeft, Height = SpreadArt.PaperBottom-SpreadArt.PaperTop,
                    Background = right ? Ink.Brush("FDFDFB") : Ink.Brush("F4F4F1"), CornerRadius = right ?
                        new CornerRadius(0,22,22,0) : new CornerRadius(22,0,0,22)
                };
                Canvas.SetLeft(panel,right ? Mid : SpreadArt.PaperLeft);
                Canvas.SetTop(panel,SpreadArt.PaperTop);
                _stage.Children.Insert(_stage.Children.Count-2,panel);
                return panel;
            }
            var lifting = Stack(forward);
            var landing = Stack(!forward);
            var leaves = new GeometryModel3D[count];
            for (int i=0; i<count; i++)
            {
                var mesh = new MeshGeometry3D { TriangleIndices = _mesh!.TriangleIndices,
                    TextureCoordinates = _mesh.TextureCoordinates };
                var front = i == 0 ? first : forward ? frontPaper : backPaper;
                var back = i == count-1 ? last : forward ? backPaper : frontPaper;
                leaves[i] = new GeometryModel3D(mesh, forward ? front : back)
                    { BackMaterial = forward ? back : front };
            }
            int gap = 116 - 2*count;
            const int flight = 325;
            int lastLift = (count-1)*gap;
            duration = lastLift + flight;
            int length = duration;
            // One clock keeps the cascade continuous even on slower GPUs.
            void Paint(double t)
            {
                double elapsed = t*length;
                lifting.Visibility = elapsed < lastLift ? Visibility.Visible : Visibility.Hidden;
                landing.Visibility = elapsed < flight*.94 ? Visibility.Hidden : Visibility.Visible;
                for (int i=0; i<count; i++)
                {
                    double p = (elapsed - i*gap)/flight;
                    if (p < 0) break;
                    var model = leaves[i];
                    if (p >= 1)
                    {
                        if (group.Children.Contains(model)) group.Children.Remove(model);
                        continue;
                    }
                    if (!group.Children.Contains(model)) group.Children.Add(model);
                    Pose(p*p*(3-2*p),forward,false,(MeshGeometry3D)model.Geometry);
                }
            }
            Paint(0);
            return Paint;
        }

        private Task Tween(int duration, Action<double>? paint, bool linear = false)
        {
            if (_skipped) return Task.CompletedTask;
            var result = new TaskCompletionSource<bool>();
            var watch = Stopwatch.StartNew();
            // The deadline also finishes a turn if Windows suspends rendering while minimized.
            var deadline = new DispatcherTimer(DispatcherPriority.Normal)
                { Interval = TimeSpan.FromMilliseconds(duration + (paint == null ? 0 : 150)) };
            void End(object? sender, EventArgs e)
            {
                if (result.Task.IsCompleted) return;
                deadline.Stop();
                deadline.Tick -= End;
                CompositionTarget.Rendering -= Render;
                _skip = null;
                result.TrySetResult(true);
            }
            void Render(object? sender, EventArgs e)
            {
                // A render event already being dispatched may outlive a skip or minimize.
                if (result.Task.IsCompleted) return;
                RenderedFrames++;
                double u = Math.Min(1, watch.Elapsed.TotalMilliseconds / duration);
                paint?.Invoke(linear ? u : u*u*(3-2*u));
                if (u >= 1) End(null, EventArgs.Empty);
            }
            _skip = () => End(null,EventArgs.Empty);
            if (paint != null) CompositionTarget.Rendering += Render;
            deadline.Tick += End;
            deadline.Start();
            return result.Task;
        }
    }
}
