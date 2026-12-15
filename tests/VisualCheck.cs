using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DayJournal.Design;
using DayJournal.Storage;

namespace DayJournal.Tests
{
    public static partial class Check
    {
        internal const string FixtureText = "换行测试 01\r\n\r\n中文与 English 42";

        // Test-only color patterns. No bundled photos or persistent test notebook.
        private static BitmapSource Pattern(int index)
        {
            const int size=680, stride=size*3;
            var pixels=new byte[size*stride];
            for(int y=0; y<size; ++y)
                for(int x=0; x<size; ++x)
                {
                    int start=y*stride+x*3;
                    pixels[start+index]=205;
                    pixels[start+(index+1)%3]=(byte)(x*255/size);
                    pixels[start+(index+2)%3]=(byte)(y*255/size);
                }
            var image=BitmapSource.Create(size,size,96,96,PixelFormats.Bgr24,null,pixels,stride);
            image.Freeze();
            return image;
        }

        private static Entry WithPhotos(DateTime day) =>
            new Entry(day,FixtureText,Enumerable.Range(0,3).Select(i=>PhotoCodec.FromBitmap(Pattern(i))).ToArray());

        private static void WritePhotoArchive(string path,DateTime day)
        {
            using var output=File.Open(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
            DayArchive.Write(output,WithPhotos(day),Jan2,null);
        }

        internal static void Seed(Notebook book)
        {
            book.Save(WithPhotos(Jan1),Jan2);
            foreach (int i in new[]{2,4,8,9,13,18,21,25,30})
                book.Save(new Entry(Jan1.AddDays(i),"日记 " + i),Jan2.AddDays(i));
        }

        private static void Png(BitmapSource image,string file)
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var stream = File.Create(file);
            png.Save(stream);
        }

        internal static void Snap(JournalWindow w, string folder, string name)
        {
            w.UpdateLayout();
            var capture = PageTurn.Raster(w.Frame,(int)Math.Ceiling(w.Frame.ActualWidth),(int)Math.Ceiling(w.Frame.ActualHeight));
            Png(capture,Path.Combine(folder,name+".png"));
        }

        public static string Preview(string root) => InWindow(root,true,DrawViews);

        // Check the texture and the real moving front board, in device-independent units.
        private static void CheckCover(JournalWindow w)
        {
            var face=PageTurn.Cover();
            var pixel=new byte[4];
            Color Read(BitmapSource image,double x,double y)
            {
                image.CopyPixels(new Int32Rect((int)(x*image.PixelWidth/image.Width),
                    (int)(y*image.PixelHeight/image.Height),1,1),pixel,4,0);
                return Color.FromArgb(pixel[3],pixel[2],pixel[1],pixel[0]);
            }
            bool InkAt(double x,double y)
            {
                var c=Read(face,x,y);
                return c.A==255 && c.R<60 && c.G<60 && c.B<60;
            }
            bool GoldAt(double x,double y)
            {
                var c=Read(face,x,y);
                return c.A==255 && c.R>220 && c.G>160 && c.B<80;
            }
            That(Read(face,2,2).A==0 && Read(face,618,390).A==0 && Read(face,240,775).A==0 &&
                GoldAt(468,769),"cover has clear outer margins and a yellow ribbon at its foot");
            var grey=Read(face,500,350);
            That(CoverArt.Face.Width*4==CoverArt.Face.Height*3 && InkAt(240,200) && InkAt(541,693) &&
                grey.R>80 && grey.R<175 && Math.Abs(grey.R-grey.B)<18 && GoldAt(230,590),
                "uncropped 3:4 artwork has black, grey, gold and black panels in the original order");
            That(InkAt(65,710) && InkAt(80,710) && InkAt(95,710) && GoldAt(72,710) && GoldAt(514,665),
                "the three dots and the center of the gold seal remain visible at the foot");
            using (var source=typeof(CoverArt).Assembly.GetManifestResourceStream(CoverArt.Resource))
            using (var sha=System.Security.Cryptography.SHA256.Create())
                That(source!=null && BitConverter.ToString(sha.ComputeHash(source)).Replace("-","")==
                    "519FB5E62C63F4FCAD7605CD96CC3A2F8F186854665A66A8EAF62DE8B9ACCCC2",
                    "the executable embeds the exact original PNG");
            var papers=PageTurn.Endpapers();
            try
            {
                w.Turns.ShowCover(face,papers,0);
                w.UpdateLayout();
                var closed=PageTurn.Raster(w.Scene);
                That(!w.Bookmarks.IsVisible && Read(closed,120,390).A==0 &&
                    Read(closed,1110,390).A==0 && Read(closed,620,390).A==255,
                    "closed book is centered with no visible controls or inside pages");
                w.Turns.ShowCover(face,papers,.01);
                w.UpdateLayout();
                var opening=PageTurn.Raster(w.Scene);
                That(Enumerable.Range(314,9).All(x=>Read(opening,x,390).R<55) &&
                    Read(opening,317,390).A>240,"front board covers the white binding at lift-off");
            }
            finally { w.Turns.Clear(); }
        }

        private static string InWindow(string root,bool skip,Func<JournalWindow,Notebook,string,Task<string>> job,
            Action<Notebook>? afterClose=null, Func<DateTimeOffset>? now=null, bool seed=true, bool openPhotoPage=false,
            bool closeByBookmark=false)
        {
            var scratch=Path.Combine(root,".test",Guid.NewGuid().ToString("N"));
            var output=Path.Combine(root,".test","views");
            Directory.CreateDirectory(output);
            try
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                using var book = new Notebook(scratch);
                string? openFile=null;
                if (openPhotoPage)
                {
                    openFile=Path.Combine(scratch,"导入 测试.dayJournal");
                    WritePhotoArchive(openFile,Jan1);
                }
                else if (seed) Seed(book);
                var window = new JournalWindow(book,skip,openFile,now ?? (() => Jan2))
                {
                    WindowStartupLocation=WindowStartupLocation.Manual, ShowActivated=false, ShowInTaskbar=false,
                    Left=-24000, Top=-18000, Width=1320,Height=833
                };
                if (MonitorNumber>0) PlaceOnTestDisplay(window);
                Exception? error=null;
                string message = "";
                app.DispatcherUnhandledException += (_,e) =>
                {
                    error = e.Exception;
                    e.Handled=true;
                    app.Shutdown();
                };
                window.ContentRendered += async (_,__) =>
                {
                    try
                    {
                        await window.Ready;
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        if (MonitorNumber>0) VerifyTestDisplay(window);
                        message = await job(window,book,output);
                        if (MonitorNumber>0) VerifyTestDisplay(window);
                        if (closeByBookmark) Click(window.CloseButton);
                        else window.Close();
                    }
                    catch(Exception ex) { error = ex; app.Shutdown(); }
                };
                window.Closed += (_,__) => app.Shutdown();
                app.Run(window);
                if (error != null) throw new Exception(error.ToString());
                afterClose?.Invoke(book);
                return message;
            }
            finally
            {
                if (Path.GetDirectoryName(scratch)==Path.Combine(root,".test") && Directory.Exists(scratch))
                    Directory.Delete(scratch,true);
            }
        }

        private static async Task<string> DrawViews(JournalWindow w,Notebook book,string folder)
        {
            var output = new StringBuilder();
            Snap(w,folder,"blank");
            var blank = w.Turns.Capture();
            await w.NavigateAsync(Jan1);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Snap(w,folder,"written");
            DesktopStill(w,folder);
            w.Turns.SetBookmarkDepth(.5);
            Snap(w,folder,"bookmarks-half");
            w.Turns.SetBookmarkDepth(0);
            Snap(w,folder,"bookmarks-away");
            w.Turns.SetBookmarkDepth(1);
            Png(PhotoCodec.Preview(book.PhotoBytes(w.Current,w.Current.Photos[1]),680),Path.Combine(folder,"photo.png"));
            output.AppendLine("Window " + w.Frame.RenderSize + " / text " + w.Editor.RenderSize);
            for (int i=0;i<Math.Min(14,w.Editor.LineCount);i++)
            {
                int start=w.Editor.GetCharacterIndexFromLineIndex(i);
                output.AppendLine("line " + i + ": " + w.Editor.GetRectFromCharacterIndex(start) + " " + w.Editor.GetLineText(i).TrimEnd());
            }
            var current=w.Turns.Capture(true);
            var cover=PageTurn.Cover();
            Png(cover,Path.Combine(folder,"cover.png"));
            var papers=PageTurn.Endpapers();
            Png(papers,Path.Combine(folder,"endpaper.png"));
            foreach(double x in new[]{0,.01,.23,.49,.66,.96})
            {
                w.Turns.ShowCover(cover,papers,x);
                Snap(w,folder,"opening-"+(int)(100*x));
            }
            foreach(double x in new[]{.18,.45,.67,.89})
            {
                w.Turns.ShowLeaf(blank,current,true,x);
                Snap(w,folder,"leaf-"+(int)(100*x));
            }
            foreach (bool forward in new[]{true,false})
            {
                w.Turns.ShowLeaf(blank,current,forward,0);
                var pose=w.Turns.PrepareSeries(forward,PageTurn.SheetCount(19),out _);
                pose(.492);
                Snap(w,folder,forward ? "cascade" : "reverse");
            }
            w.Turns.ShowLeaf(blank,current,false,.2);
            Snap(w,folder,"backward");
            w.Turns.Clear();
            w.Width=910; w.Height=600;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Snap(w,folder,"small");
            w.Width=w.MinWidth;
            w.Height=w.MinHeight;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            w.Turns.ShowCover(cover,papers,0);
            Snap(w,folder,"small-cover");
            w.Turns.Clear();
            return output.ToString();
        }
    }
}
