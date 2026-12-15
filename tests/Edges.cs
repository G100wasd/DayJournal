using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DayJournal.Storage;

namespace DayJournal.Tests
{
    public static partial class Check
    {
        static partial void Extended(string sandbox)
        {
            var imageRoot=Path.Combine(sandbox,"media");
            Directory.CreateDirectory(imageRoot);
            CheckFormats(imageRoot);
            CheckCollisions(sandbox);
            CheckYear(sandbox);
        }

        private static void CheckFormats(string folder)
        {
            byte[] pixels = new byte[168*84*4];
            for(int i=0;i<pixels.Length;i+=4)
            {
                pixels[i+1]=175;
                pixels[i+2]=255;
                pixels[i+3]=(byte)(i<400 ? 0:255);
            }
            var bitmap=BitmapSource.Create(168,84,96,96,PixelFormats.Bgra32,null,pixels,168*4);
            bitmap.Freeze();
            void Encode(BitmapEncoder encoder,string name,BitmapMetadata? meta=null)
            {
                encoder.Frames.Add(BitmapFrame.Create(bitmap,null,meta,null));
                using var dest = File.Create(Path.Combine(folder,name));
                encoder.Save(dest);
            }
            Encode(new PngBitmapEncoder(),"a.png");
            Encode(new BmpBitmapEncoder(),"b.bmp");
            Encode(new GifBitmapEncoder(),"c.gif");
            Encode(new TiffBitmapEncoder(),"d.tiff");
            Encode(new JpegBitmapEncoder(),"e.jpg");
            foreach (var file in Directory.GetFiles(folder))
            {
                var photo=PhotoCodec.FromFile(file);
                var image=PhotoCodec.Preview(photo.Pending!,64);
                That(photo.Pending!.Take(8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}) &&
                    image.IsFrozen && image.PixelWidth == 64 && image.PixelHeight==32,
                    Path.GetExtension(file)+" converted to PNG, bounded thumbnail");
            }
            var transparent=PhotoCodec.Preview(PhotoCodec.FromBitmap(bitmap).Pending!,512);
            byte[] data=new byte[168*84*4];
            transparent.CopyPixels(data,168*4,0);
            That(data[3]==0 && data[403]==255,"transparent PNG alpha");
            var exif=new BitmapMetadata("jpg");
            exif.SetQuery("/app1/ifd/{ushort=274}",(ushort)6);
            exif.SetQuery("/app1/ifd/{ushort=271}","test device");
            Encode(new JpegBitmapEncoder(),"rotate.jpeg",exif);
            var rotated=PhotoCodec.FromFile(Path.Combine(folder,"rotate.jpeg"));
            var portrait=PhotoCodec.Preview(rotated.Pending!,512);
            That(portrait.PixelWidth==84 && portrait.PixelHeight==168,"EXIF orientation 6");
            That(!System.Text.Encoding.ASCII.GetString(rotated.Pending!).Contains("test device"),"camera metadata removed");
            var wide=BitmapSource.Create(5120,320,96,96,PixelFormats.Bgr24,null,new byte[5120*320*3],5120*3);
            var resized=PhotoCodec.Preview(PhotoCodec.FromBitmap(wide).Pending!,6000);
            That(resized.PixelWidth==4096 && resized.PixelHeight==256,"large photos retain aspect ratio");
            var text=Path.Combine(folder,"broken.png");
            File.WriteAllText(text,"not an image");
            Refuses<Exception>(()=>PhotoCodec.FromFile(text),"reject corrupt image");
            Refuses<ArchiveProblem>(()=>Notebook.LocalPath(@"\\example.invalid\archive\photo.jpg"),"reject UNC without opening");
        }

        private static void CheckCollisions(string sandbox)
        {
            var root=Path.Combine(sandbox,"collisions");
            using var book = new Notebook(root);
            var first=book.Save(new Entry(Jan1,"first"),Jan2,Jan2.Date.Key());
            var other=new Entry(Jan2.Date,"second");
            Refuses<ArchiveProblem>(()=>book.Save(other,Jan2),"custom filename overlaps a different calendar day");
            book.Save(other,Jan2,"补写");
            book.Scan();
            That(book.Open(Jan1).Text=="first" && book.Open(Jan2.Date).Text=="second","custom filenames remain independent");
            var file=Path.Combine(book.DirectoryPath,first.FileName!);
            var unsaved=first.Edit("text rescue",first.Photos,Jan2);
            File.WriteAllText(file,"external");
            Refuses<ArchiveProblem>(()=>book.Save(unsaved,Jan2),"protect externally replaced file");
            string rescued=book.Export(unsaved,Jan2);
            That(DayArchive.Read(rescued).Text=="text rescue" && File.ReadAllText(file)=="external","export new text independently of damaged original");
            var longName=book.Save(new Entry(Jan1.AddDays(6),"test"),Jan2,new string('天',90));
            string extra=book.Export(longName,Jan2.AddDays(1),true);
            That(Notebook.SafeName(Path.GetFileName(extra))==Path.GetFileName(extra) && DayArchive.Read(extra).SavedAt==Jan2,
                "export preserves saved time and can be imported with long original name");
            string another=book.Export(longName,Jan2.AddDays(1),true);
            That(extra!=another && File.Exists(extra),"rapid duplicate export makes separate copy");
            Refuses<InvalidDataException>(()=>book.Save(new Entry(Jan1.Step(4),"",new[] { Photo.Create(new byte[32]) }),Jan2),
                "reject invalid PNG header");
            Refuses<InvalidDataException>(()=>book.Save(new Entry(Jan1.AddDays(7),new string('中',1450000)),Jan2),
                "markdown size limit");
            That(!book.Has(Jan1.AddDays(7)),"no partial oversized file");
            var options = new Preferences { ChineseFont=2, Animate=false, Rules=false, Size=26 };
            options.Save(book.StatePath);
            var restored=Preferences.Load(book.StatePath);
            That(!restored.Animate && !restored.Rules && restored.ChineseFont==2 && restored.Size==26,"preference round-trip");
            File.WriteAllText(Path.Combine(book.StatePath,"preferences.json"),
                "{\"Font\":1,\"Animate\":false,\"Rules\":false,\"Size\":26}");
            var legacy=Preferences.Load(book.StatePath);
            That(legacy.ChineseFont==0 && !legacy.Animate && !legacy.Rules && legacy.Size==26,
                "previous font settings adopt SimSun without resetting non-font preferences");
            File.WriteAllText(Path.Combine(book.StatePath,"preferences.json"),"{");
            That(Preferences.Load(book.StatePath).ChineseFont==0,"corrupt preference fallback");
            var page=book.Save(new Entry(Jan1.AddDays(8),"original",new[]{Photo.Create(SmallPng)}),Jan2);
            string archive=Path.Combine(book.DirectoryPath,page.FileName!);
            using(var zip=new ZipArchive(File.Open(archive,FileMode.Open),ZipArchiveMode.Update))
            {
                string name=page.Photos.Single().Path;
                zip.GetEntry(name).Delete();
                using var data=zip.CreateEntry(name).Open();
                data.WriteByte(9);
            }
            var bad=book.Open(page.Day);
            Refuses<InvalidDataException>(()=>book.PhotoBytes(bad,bad.Photos.Single()),"reject corrupted image bytes");
            Refuses<InvalidDataException>(()=>book.Save(bad.Edit("new text",bad.Photos,Jan2),Jan2),"corrupt attachment cannot silently propagate");
            That(book.Open(page.Day).Text=="original","original survives bad attachment");
        }

        private static void CheckYear(string sandbox)
        {
            var root=Path.Combine(sandbox,"365");
            using var book=new Notebook(root);
            for (int i=0;i<365;i++)
            {
                var date=Jan1.AddDays(i);
                string name=i%9==0 ? ("自定义 "+i) : date.Key();
                using var stream=File.Create(Path.Combine(book.DirectoryPath,name+DayArchive.Extension));
                var entry=new Entry(date,"第 "+i+" 天。"+(i==0 ? "唯一的测试关键词" : ""));
                DayArchive.Write(stream,entry,Jan2.AddDays(i),null);
            }
            var sw=Stopwatch.StartNew();
            book.Scan();
            long scan=sw.ElapsedMilliseconds;
            That(Enumerable.Range(0,365).All(i=>book.Has(Jan1.AddDays(i))) && book.Warnings.Length==0,"365 days / lookup index");
            sw.Restart();
            var hits=book.Search("唯一的测试关键词",default);
            long search=sw.ElapsedMilliseconds;
            That(hits.Count==1 && hits[0].Date==Jan1,"365 days / full-text match");
            That(book.Search("",default).Count==100 && book.Search("",default).First().Date==Jan1.AddDays(364),
                "search result display limit and order");
            Report.Add("365 local entries, manifest scan "+scan+" ms, keyword scan "+search+" ms");
        }
    }
}
