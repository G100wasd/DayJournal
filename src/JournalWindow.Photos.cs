using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using DayJournal.Design;
using DayJournal.Storage;

namespace DayJournal
{
    public partial class JournalWindow
    {
        private const int PerGroup = 3;
        private int _galleryStart, _galleryGeneration, _photoIndex, _previewGeneration;
        private static readonly string[] ImageSuffixes = { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".gif" };

        private void WirePhotos()
        {
            ChooseImage.Click += (_,__) => ChoosePhotos();
            EmptyPhoto.Click += (_,__) => ChoosePhotos();
            BackPhotos.Click += async (_,__) => await PhotoGroup(-1);
            NextPhotos.Click += async (_,__) => await PhotoGroup(1);
            Gallery.PreviewMouseWheel += async (_,e) =>
            {
                if (_photos.Count <= PerGroup) return;
                e.Handled = true;
                await PhotoGroup(e.Delta < 0 ? 1 : -1);
            };
            LightClose.Click += (_,__) => HidePicture();
            PrevImage.Click += async (_,__) => await ShowPicture(_photoIndex-1);
            NextImage.Click += async (_,__) => await ShowPicture(_photoIndex+1);
            RemoveImage.Click += (_,__) => ConfirmRemove();
            PreviewDragOver += Dragging;
            PreviewDragEnter += Dragging;
            // Leaving a visible edge can occur well inside the rectangular window bounds.
            PreviewDragLeave += (_,__) => DragTarget.Visibility = Visibility.Collapsed;
            Deactivated += (_,__) => DragTarget.Visibility = Visibility.Collapsed;
            PreviewDrop += async (_, e) =>
            {
                DragTarget.Visibility = Visibility.Collapsed;
                if (_busy || _locked || OverlayOpen || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Handled = true;
                try
                {
                    if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
                    {
                        if (IsPackage(paths)) await ImportFile(paths[0]);
                        else await AddFiles(paths);
                    }
                }
                catch (Exception ex) { Notify(Problem(ex)); }
            };
        }

        private static bool IsPackage(string[] paths) => paths.Length == 1 &&
            string.Equals(Path.GetExtension(paths[0]),DayArchive.Extension,StringComparison.OrdinalIgnoreCase);

        private void Dragging(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            if (_busy || _locked || OverlayOpen) return;
            try
            {
                if (!(e.Data.GetData(DataFormats.FileDrop) is string[] paths)) return;
                bool journal = IsPackage(paths);
                if (!journal && !paths.Any(IsImage)) return;
                e.Effects = DragDropEffects.Copy;
                DragLabel.Text = journal ? "松开鼠标，导入日记" : "添加照片到 " + _entry.Day.PageLabel();
                DragTarget.Visibility = Visibility.Visible;
            }
            catch (Exception) { DragTarget.Visibility = Visibility.Collapsed; }
        }

        private static bool IsImage(string path) => ImageSuffixes.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);

        private async void ChoosePhotos()
        {
            if (_busy || _locked || OverlayOpen) return;
            try
            {
                var dialog = new OpenFileDialog
                {
                    Title = "选择照片 · 长边超过 4096 像素将等比缩小",
                    Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.gif",
                    Multiselect = true, CheckFileExists = true, DereferenceLinks = false, RestoreDirectory = true
                };
                if (dialog.ShowDialog(this) == true) await AddFiles(dialog.FileNames);
                else FocusWriter();
            }
            catch (Exception ex) { Notify(Problem(ex)); }
        }

        private bool TryPastePhoto()
        {
            if (_busy || _locked || OverlayOpen) return false;
            try
            {
                if (Clipboard.ContainsFileDropList())
                {
                    string[] files = Clipboard.GetFileDropList().Cast<string>().Where(IsImage).ToArray();
                    if (files.Length > 0) { _ = AddFiles(files); return true; }
                }
                if (!Clipboard.ContainsImage()) return false;
                BitmapSource? source = Clipboard.GetImage();
                if (source == null) return false;
                source.Freeze();
                _ = AddPictures(new Func<Photo>[] { () => PhotoCodec.FromBitmap(source) });
                return true;
            }
            catch (Exception ex) { Notify(Problem(ex)); return true; }
        }

        internal Task AddFiles(IEnumerable<string> paths)
        {
            var jobs = paths.Where(IsImage).Select(p => new Func<Photo>(() => PhotoCodec.FromFile(p))).ToArray();
            if (jobs.Length == 0) { Notify("请选择本机 PNG、JPEG、BMP、TIFF 或 GIF 图片。"); return Task.CompletedTask; }
            return AddPictures(jobs);
        }

        private Task AddPictures(IReadOnlyList<Func<Photo>> sources) => WithPage(async () =>
        {
            if (_locked) return;
            int capacity = DayArchive.MaxPhotos - _photos.Count;
            if (capacity <= 0) { Notify("本页已放满 60 张照片。"); return; }
            long total = _entry.FileName == null || _photos.Count == 0 ? 0 : await Task.Run(() =>
                DayArchive.StoredBytes(Path.Combine(_book.DirectoryPath,_entry.FileName),_entry));
            var added = new List<Photo>();
            string? issue = null;
            for (int i = 0; i < Math.Min(capacity,sources.Count); i++)
            {
                Notify($"正在放入照片   {i+1} / {sources.Count}", 8000);
                try
                {
                    Photo photo = await Task.Run(sources[i]);
                    if (total + photo.Pending!.Length > DayArchive.MaxAllPhotos)
                    {
                        issue = "照片总量已达到 192 MiB。"; break;
                    }
                    total += photo.Pending.Length;
                    added.Add(photo);
                }
                catch (Exception ex) { issue = Problem(ex); }
            }
            if (added.Count > 0)
            {
                _photos.AddRange(added);
                _galleryStart = (_photos.Count-1)/PerGroup*PerGroup;
                MarkChanged();
                await RefreshPhotos();
                if (!await SaveAsync()) return;
            }
            if (added.Count == sources.Count) Toast.Visibility = Visibility.Collapsed;
            else Notify($"已添加 {added.Count} 张，跳过 {sources.Count-added.Count} 张。" + (issue ?? "每页最多 60 张。"),5800);
        });

        private async Task PhotoGroup(int delta)
        {
            if (_busy || OverlayOpen) return;
            int target = _galleryStart + delta * PerGroup;
            if (target < 0 || target >= _photos.Count) return;
            _galleryStart = target;
            await RefreshPhotos();
        }

        private async Task RefreshPhotos()
        {
            int ticket = ++_galleryGeneration;
            int count = _photos.Count;
            if (_galleryStart >= count) _galleryStart = Math.Max(0,(count-1)/PerGroup*PerGroup);
            PhotoCount.Text = count > 0 ? count.ToString("00",JournalDate.Invariant) : "";
            GalleryNav.Visibility = count > PerGroup ? Visibility.Visible : Visibility.Collapsed;
            PhotoPage.Text = $"{1+_galleryStart/PerGroup} / {(count+PerGroup-1)/PerGroup}";
            BackPhotos.IsEnabled = _galleryStart > 0;
            NextPhotos.IsEnabled = _galleryStart + PerGroup < count;
            EmptyPhoto.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Cards.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Cards.Children.Clear();
            var day = _entry;
            int start = _galleryStart;
            Photo[] shown = _photos.Skip(start).Take(PerGroup).ToArray();
            for (int i=0; i<shown.Length; i++)
            {
                int index = start+i;
                Photo photo = shown[i];
                BitmapSource? thumb = null;
                try { thumb = await Task.Run(() => PhotoCodec.Preview(_book.PhotoBytes(day,photo))); }
                catch (Exception ex) { if (ticket == _galleryGeneration) Notify("无法显示照片。" + Problem(ex),5000); }
                if (ticket != _galleryGeneration) return;
                var button = Card(thumb,i,index);
                button.Click += async (_,__) => await ShowPicture(index);
                Cards.Children.Add(button);
            }
        }

        private Button Card(BitmapSource? thumb, int slot, int index)
        {
            var button = new Button
            {
                Style = (Style)FindResource("Flat"),
                ToolTip = "查看照片 " + (index+1) + " · 右键移除",
                Width = 150, Height = 173
            };
            AutomationProperties.SetName(button,"查看照片 " + (index+1));
            button.PreviewMouseRightButtonUp += (_,e) =>
            {
                e.Handled = true;
                _photoIndex = index;
                ConfirmRemove();
            };
            var stack = new Grid { Width = 150, Height = 173 };
            var frame = new Border
            {
                Margin = new Thickness(1,10,1,6), Padding = new Thickness(1),
                Background = Ink.Brush("E2E2DC"), CornerRadius = new CornerRadius(9)
            };
            if (thumb != null)
            {
                var image = new ImageBrush(thumb) { Stretch=Stretch.UniformToFill,AlignmentX=AlignmentX.Center,AlignmentY=AlignmentY.Center };
                RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
                frame.Child = new Border { Background = image, CornerRadius = new CornerRadius(8) };
            }
            else frame.Child = new TextBlock { Text="无法预览", VerticalAlignment=VerticalAlignment.Center,
                TextAlignment=TextAlignment.Center, Foreground=(Brush)FindResource("Muted") };
            stack.Children.Add(frame);
            button.Content = stack;
            return button;
        }

        private async Task ShowPicture(int index)
        {
            if (_busy || index < 0 || index >= _photos.Count) return;
            int generation = ++_previewGeneration;
            _photoIndex = index;
            Lightbox.Visibility = Visibility.Visible;
            LightClose.Focus();
            PrevImage.IsEnabled = index > 0;
            NextImage.IsEnabled = index+1 < _photos.Count;
            PictureInfo.Text = _entry.Day.Key() + "       " + (index+1) + "  /  " + _photos.Count;
            var photo = _photos[index];
            var page = _entry;
            FullImage.Source = null;
            try
            {
                var large = await Task.Run(() => PhotoCodec.Preview(_book.PhotoBytes(page,photo),2200));
                if (generation == _previewGeneration) FullImage.Source = large;
            }
            catch (Exception ex)
            {
                if (generation != _previewGeneration) return;
                HidePicture();
                Notify(Problem(ex));
            }
        }

        private void HidePicture()
        {
            ++_previewGeneration;
            Lightbox.Visibility = Visibility.Collapsed;
            FullImage.Source = null;
            FocusWriter();
        }

        private void ConfirmRemove()
        {
            int index = _photoIndex;
            if (index < 0 || index >= _photos.Count) return;
            HidePicture();
            Confirm("移除照片", $"从 {_entry.Day.Key()} 的日记移除第 {index+1} 张照片？本机原图会保留。", "移除",
                () => WithPage(async () =>
                {
                    _photos.RemoveAt(index);
                    MarkChanged();
                    await RefreshPhotos();
                    await SaveAsync();
                }));
        }
    }
}
