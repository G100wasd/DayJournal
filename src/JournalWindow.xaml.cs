using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DayJournal.Design;
using DayJournal.Storage;

namespace DayJournal
{
    public partial class JournalWindow : Window
    {
        private readonly Notebook _book;
        private readonly Preferences _preferences;
        private readonly PageTurn _turn;
        private readonly Func<DateTimeOffset> _now;
        private readonly string? _launchFile;
        private readonly bool _skipMotion;
        private readonly List<Photo> _photos = new List<Photo>();
        private readonly SemaphoreSlim _saveGate = new SemaphoreSlim(1,1);
        private readonly DispatcherTimer _debounce = Timer(1450);
        private readonly DispatcherTimer _counter = Timer(150);
        private readonly DispatcherTimer _clock = Timer(60000);
        private readonly DispatcherTimer _toast = Timer(3100);
        private readonly TaskCompletionSource<bool> _started = new TaskCompletionSource<bool>();

        private Entry _entry;
        private DateTime _month, _today;
        private DateTimeOffset? _firstEdit;
        private bool _dirty, _loading, _saving, _locked, _busy, _closing, _canClose, _closeAfter;
        private long _version;
        private string? _saveError;
        private int _textLength;
        private bool Animate => _preferences.Animate && !_skipMotion && SystemParameters.ClientAreaAnimation;
        private bool OverlayOpen => Veil.IsVisible || Lightbox.IsVisible;
        internal Task Ready => _started.Task;
        internal bool Busy => _busy;
        internal Entry Current => _entry;
        internal PageTurn Turns => _turn;

        internal JournalWindow(Notebook notebook, bool skipMotion = false, string? openFile = null,
            Func<DateTimeOffset>? clock = null)
        {
            _book = notebook;
            _now = clock ?? (() => DateTimeOffset.Now);
            _skipMotion = skipMotion;
            _launchFile = openFile;
            _today = _now().Date;
            _entry = new Entry(_today);
            _month = _today.Month();
            _preferences = Preferences.Load(_book.StatePath);
            InitializeComponent();
            _turn = new PageTurn(Motion,Spread,Bookmarks);
            var area = SystemParameters.WorkArea;
            MinWidth = Math.Min(MinWidth,Math.Max(600,area.Width-24));
            MinHeight = Math.Min(MinHeight,Math.Max(400,area.Height-24));
            Width = Math.Min(Width, Math.Max(MinWidth,area.Width-48));
            Height = Math.Min(Height, Math.Max(MinHeight,area.Height-42));
            _busy = true;
            PageBox.IsHitTestVisible = false;
            // Startup can bind the text before asynchronous photo decoding ends.
            // As on later turns, don't accept edits while change tracking is paused.
            Editor.IsReadOnly = true;
            ApplyType();
            WireTransparentWindow();
            if (Animate) _turn.PrepareCover();
            Loaded += OnLoaded;
            Closing += OnClosing;
            Closed += (_,__) =>
            {
                _clock.Stop(); _debounce.Stop(); _counter.Stop(); _toast.Stop();
                _searchCancel?.Cancel();
                _turn.Skip();
            };
            CloseButton.Click += (_,__) => Close();
            StateChanged += (_,__) =>
            {
                bool max = WindowState == WindowState.Maximized;
                ResizeGrip.Visibility = max ? Visibility.Collapsed : Visibility.Visible;
                LayoutFloatingWindow();
                if (WindowState == WindowState.Minimized) _turn.Skip();
            };
            PreviewMouseLeftButtonDown += (_,e) => { if (_turn.Running) { e.Handled = true; _turn.Skip(); } };
            PreviewKeyDown += OnKeys;
            MonthBefore.Click += (_,__) => ShowMonth(_month.StepMonth(-1));
            MonthAfter.Click += (_,__) => ShowMonth(_month.StepMonth(1));
            TodayButton.Click += async (_,__) => await NavigateAsync(_now().Date);
            DayBefore.Click += async (_,__) => await NavigateAsync(_entry.Day.Step(-1));
            DayAfter.Click += async (_,__) => await NavigateAsync(_entry.Day.Step(1));
            PageDate.Click += (_,__) =>
            {
                if (_month != _entry.Day.Month()) { ShowMonth(_entry.Day); Editor.Focus(); }
                else DateDialog();
            };
            PickMonth.Click += (_,__) => MonthDialog(_month.Year);
            Editor.TextChanged += (_,e) =>
            {
                if (_loading) return;
                // Avoid materializing the entire TextBox.Text on each keystroke.
                foreach (var change in e.Changes) _textLength += change.AddedLength - change.RemovedLength;
                MarkChanged();
            };
            Editor.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,e) =>
            {
                Lines.Offset = e.VerticalOffset; Lines.InvalidateVisual();
            }));
            _debounce.Tick += async (_,__) =>
            {
                _debounce.Stop();
                if (!_busy) await SaveAsync();
            };
            _clock.Tick += (_,__) => UpdateClock();
            _counter.Tick += (_,__) => CountNow();
            _toast.Tick += (_,__) => { _toast.Stop(); Toast.Visibility = Visibility.Collapsed; };
            Ribbon.Click += async (_,__) => await SaveNow();
            StateButton.Click += async (_,__) => await SaveNow();
            WirePhotos();
            WireMenus();
        }

        private static DispatcherTimer Timer(int ms) => new DispatcherTimer(DispatcherPriority.Background)
            { Interval = TimeSpan.FromMilliseconds(ms) };
        private static void Restart(DispatcherTimer timer) { timer.Stop(); timer.Start(); }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= OnLoaded;
            string? warning = null;
            try
            {
                await Task.Run(_book.Scan);
                Entry? launch = null;
                if (!string.IsNullOrWhiteSpace(_launchFile))
                {
                    try
                    {
                        launch = await Task.Run(() => _book.Import(_launchFile!));
                    }
                    catch (Exception issue) { warning = Problem(issue); }
                }
                try { await BindPage(launch ?? await Task.Run(() => _book.Open(_today))); }
                catch (Exception issue)
                {
                    warning = Problem(issue);
                    await BindPage(new Entry(_today), true);
                }
                UpdateClock();
                if (_turn.Running)
                {
                    try { await _turn.OpenAsync(); }
                    catch (Exception ex) { _turn.Clear(); warning = "已关闭本次动画。" + Problem(ex); }
                }
                else Spread.Opacity = 1;
                if (warning == null && _book.Warnings.Length > 0) warning = _book.Warnings[0];
                if (warning != null) Notify(warning,6500);
                _started.TrySetResult(true);
            }
            catch (Exception ex)
            {
                _turn.Clear();
                _locked = true;
                _started.TrySetException(ex);
                Notify(Problem(ex),12000);
            }
            finally { FinishBusy(); }
        }

        private async Task BindPage(Entry page, bool locked = false)
        {
            _loading = true;
            try
            {
                _entry = page;
                _locked = locked;
                _photos.Clear(); _photos.AddRange(page.Photos);
                _firstEdit = null;
                _saveError = null;
                _dirty = false;
                _version++;
                _debounce.Stop();
                _galleryStart = 0;
                Editor.IsUndoEnabled = false;
                Editor.Text = page.Text;
                _textLength = Editor.Text.Length;
                Editor.IsUndoEnabled = true;
                Editor.CaretIndex = 0;
                Editor.ScrollToHome();
                Lines.Offset = 0;
                Lines.InvalidateVisual();
                Hint.Text = locked ? "这篇日记无法读取，请检查原文件。" : "写下此刻的想法…";
                Hint.Visibility = page.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                DayLabel.Text = page.Day.PageLabel();
                PageDate.ToolTip = (page.FileName ?? "尚未创建文件") + "\n定位日记日期或跳转到其他日期   Ctrl + G";
                DayBefore.IsEnabled = page.Day > JournalDate.First;
                DayAfter.IsEnabled = page.Day < JournalDate.Last;
                ShowMonth(page.Day);
                CountNow();
                RefreshStatus();
                await RefreshPhotos();
            }
            finally { _loading = false; }
        }

        private void ShowMonth(DateTime day)
        {
            _month = day.Month();
            MonthTitle.Text = _month.MonthLabel();
            MonthBefore.IsEnabled = _month > JournalDate.First;
            MonthAfter.IsEnabled = _month < JournalDate.Last.Month();
            Dates.Children.Clear();
            var grid = _month.Grid().ToArray();
            Dates.Rows = grid.Length/7;
            foreach (var d in grid)
            {
                if (!d.HasValue) { Dates.Children.Add(new Border()); continue; }
                DateTime date = d.Value;
                var cell = new DayCell(date,date.Month == _month.Month,date == _entry.Day,
                    date == _today,_book.Has(date),_book.Blocked(date));
                cell.Click += async (_,__) => await NavigateAsync(date);
                Dates.Children.Add(cell);
            }
        }

        private Task ShowTurn(Entry target)
        {
            int days = (target.Day - _entry.Day).Days;
            if (!Animate || days == 0 || _closeAfter || WindowState == WindowState.Minimized)
                return BindPage(target);
            return _turn.TurnAsync(days, () => BindPage(target));
        }

        internal Task NavigateAsync(DateTime date)
        {
            if (date.Date == _entry.Day && !_locked)
            {
                ShowMonth(date);
                FocusWriter();
                return Task.CompletedTask;
            }
            return WithPage(async () => await ShowTurn(await Task.Run(() => _book.Open(date.Date))));
        }

        private void FocusWriter()
        {
            if (IsActive && !_busy && !_closing && !OverlayOpen && !_locked) Editor.Focus();
        }

        private void FinishBusy()
        {
            _busy = false;
            PageBox.IsHitTestVisible = true;
            Editor.IsReadOnly = _locked;
            ChooseImage.IsEnabled = EmptyPhoto.IsEnabled = Ribbon.IsEnabled = !_locked;
            if (_dirty && _saveError == null) Restart(_debounce);
            FocusWriter();
            if (_closeAfter)
            {
                _closeAfter = false;
                Dispatcher.BeginInvoke(new Action(Close));
            }
        }

        private async Task WithPage(Func<Task> action, bool saveFirst = true)
        {
            if (_busy || _closing || OverlayOpen) return;
            _busy = true;
            Editor.IsReadOnly = true;
            PageBox.IsHitTestVisible = false;
            _debounce.Stop();
            try
            {
                if (saveFirst && !await SaveAsync()) return;
                await action();
            }
            catch (Exception ex) { Notify(Problem(ex),6200); }
            finally { FinishBusy(); }
        }

        internal void UpdateClock()
        {
            var now = _now();
            if (now.Date != _today)
            {
                _today = now.Date;
                ShowMonth(_month);
            }
            if (_entry.SavedAt == null || _dirty) RefreshStatus();
            _clock.Stop();
            _clock.Interval = TimeSpan.FromMilliseconds(60040-now.Second*1000-now.Millisecond);
            _clock.Start();
        }

        private void RefreshStatus()
        {
            var stamp = _dirty || _entry.SavedAt == null ? _now() : _entry.SavedAt.Value;
            TimeLabel.Text = stamp.ToString("HH:mm",JournalDate.Invariant);
            StampDate.Text = stamp.ShortStamp();
            StampYear.Text = stamp.WeekStamp();
            string StampText(DateTimeOffset? t) => t?.ToString("yyyy-MM-dd HH:mm:ss zzz",JournalDate.Invariant) ?? "—";
            Stamp.ToolTip = "首次记录  " + StampText(_entry.CreatedAt ?? _firstEdit) + "\n上次保存  " +
                StampText(_entry.SavedAt) + "\n归属日期  " + _entry.Day.Key();
            StateButton.Content = _locked ? "只读" : _saving ? "保存中…" : _saveError != null ? "保存失败" :
                _dirty ? "待保存" : _entry.FileName != null ? "已保存" : "当前时间";
            StateButton.Foreground = _saveError != null ? Ink.Brush("A33D24") : (Brush)FindResource("Muted");
            StateButton.ToolTip = _saveError ?? (_entry.FileName == null ? "开始输入后将自动保存" :
                _entry.FileName + "\n保存   Ctrl + S");
        }

        private Entry Snapshot() => _entry.Edit(Editor.Text, _photos, _firstEdit ?? _now());

        private void MarkChanged()
        {
            if (_loading || _locked) return;
            _version++;
            _firstEdit ??= _now();
            bool refresh = !_dirty || _saveError != null;
            _dirty = true;
            _saveError = null;
            Hint.Visibility = _textLength == 0 ? Visibility.Visible : Visibility.Collapsed;
            Restart(_debounce);
            Restart(_counter);
            if (refresh) RefreshStatus();
        }

        private void CountNow()
        {
            _counter.Stop();
            string text = Editor.Text;
            _textLength = text.Length;
            Hint.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Characters.Text = JournalDate.CountCharacters(text).ToString("N0",JournalDate.Invariant) + " 字";
        }

        // A queued navigation/close waits for the latest edit, even if a debounced save
        // is already writing a previous version. UI input remains enabled during autosave.
        internal async Task<bool> SaveAsync(string? initialName = null)
        {
            await _saveGate.WaitAsync();
            try
            {
                if (_locked || !_dirty) return true;
                // A manual save can get here before the 150 ms count timer fires.
                // Keep the displayed count in sync with the text being saved.
                if (_counter.IsEnabled) CountNow();
                if (_entry.FileName == null && _photos.Count == 0 && string.IsNullOrWhiteSpace(Editor.Text))
                {
                    _dirty = false; _firstEdit = null; _saveError = null;
                    RefreshStatus();
                    return true;
                }
                _saving = true; _debounce.Stop(); RefreshStatus();
                var snap = Snapshot();
                long snapshotVersion = _version;
                var stamp = _now();
                var result = await Task.Run(() => _book.Save(snap,stamp,initialName));
                bool first = _entry.FileName == null;
                _entry = result;
                _dirty = _version != snapshotVersion;
                _saveError = null;
                for (int i = 0; i < _photos.Count; i++)
                    if (_photos[i].Pending != null)
                    {
                        var photo = result.Photos.FirstOrDefault(p => p.Id == _photos[i].Id);
                        if (photo != null) _photos[i] = photo;
                    }
                if (first)
                {
                    PageDate.ToolTip = result.FileName + "\n点击定位到日记日期";
                    ShowMonth(_month);
                }
                if (_dirty) Restart(_debounce);
                return true;
            }
            catch (Exception problem)
            {
                _saveError = Problem(problem);
                Notify("保存失败，已保留本页。" + _saveError,7600);
                return false;
            }
            finally { _saving = false; RefreshStatus(); _saveGate.Release(); }
        }

        private async Task SaveNow()
        {
            if (OverlayOpen || _busy || _closing || _locked) return;
            if (await SaveAsync() && !_dirty)
                Notify(_entry.FileName == null ? "写下文字或添加照片后即可保存。" : "已保存到 " + _entry.FileName);
            FocusWriter();
        }

        private async void OnClosing(object? sender, CancelEventArgs e)
        {
            if (_canClose) return;
            e.Cancel = true;
            if (_closing) return;
            if (_busy) { _closeAfter = true; _turn.Skip(); return; }
            _closing = true;
            Editor.IsReadOnly = true;
            _debounce.Stop();
            await Dispatcher.Yield(DispatcherPriority.Background);
            bool saved = await SaveAsync();
            if (saved)
            {
                _canClose = true;
                Close();
            }
            else
            {
                _closing = false;
                Editor.IsReadOnly = _locked;
                CloseProblem();
            }
        }

        private void ApplyType()
        {
            Editor.FontFamily = Hint.FontFamily = JournalFonts.Body[_preferences.ChineseFont].Family;
            Editor.FontSize = Hint.FontSize = _preferences.Size;
            int lines = Math.Max(9,(int)Math.Round(504.0/(_preferences.Size+14)));
            Lines.Pitch = 504.0/lines;
            TextBlock.SetLineHeight(Editor,Lines.Pitch);
            Hint.LineHeight = Lines.Pitch;
            Lines.Visibility = _preferences.Rules ? Visibility.Visible : Visibility.Collapsed;
            Lines.InvalidateVisual();
        }

        private void Notify(string text,int ms = 3000)
        {
            Notice.Text = text;
            Toast.Visibility = Visibility.Visible;
            _toast.Interval = TimeSpan.FromMilliseconds(ms);
            Restart(_toast);
        }

        private static string Problem(Exception ex)
        {
            if (ex is UnauthorizedAccessException) return "没有访问权限，请检查本地文件夹。";
            if (ex is FileNotFoundException) return "找不到原文件，请检查日记文件夹。";
            if (ex is NotSupportedException || ex is FileFormatException) return "图片格式不支持或文件不完整。";
            if (ex is InvalidDataException || ex is IOException || ex is ArgumentException) return ex.Message;
            return "操作未完成。" + ex.Message;
        }
    }
}
