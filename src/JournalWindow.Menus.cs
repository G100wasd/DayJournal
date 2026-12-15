using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DayJournal.Design;
using DayJournal.Storage;
using Microsoft.Win32;

namespace DayJournal
{
    public partial class JournalWindow
    {
        private CancellationTokenSource? _searchCancel;
        private Action? _enterAction;
        private Action? _dismissed;
        private void WireMenus()
        {
            BookButton.Click += (_,__) => BookDialog();
            DialogClose.Click += (_,__) => Dismiss();
            Veil.MouseDown += (_,e) => { if (e.OriginalSource == Veil) { e.Handled = true; Dismiss(); } };
        }

        private void Dismiss()
        {
            _searchCancel?.Cancel(); _searchCancel = null;
            _enterAction = null;
            Veil.Visibility = Visibility.Collapsed;
            DialogBody.Children.Clear();
            var cleanup = _dismissed;
            _dismissed = null;
            cleanup?.Invoke();
            FocusWriter();
        }

        private void Panel(string title, double width = 440)
        {
            if (Veil.IsVisible) Dismiss();
            DialogTitle.Text = title;
            Toast.Visibility = Visibility.Collapsed;
            DialogScroller.ScrollToTop();
            Dialog.Width = width;
            Veil.Visibility = Visibility.Visible;
            DialogClose.Focus();
        }

        private TextBlock Caption(string text, double size = 14, bool muted = false) =>
            new TextBlock
            {
                Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource(muted ? "Muted" : "Black"),
                VerticalAlignment = VerticalAlignment.Center
            };

        private Button ButtonFor(string title, Action action, string style = "Action")
        {
            var b = new Button { Style = (Style)FindResource(style), Content = title };
            b.Click += (_,__) => action();
            return b;
        }

        private TextBox Field(string initial)
        {
            var edit = new TextBox
            {
                Text = initial, FontSize = 16, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                CaretBrush = Ink.Graphite, Foreground = Ink.Graphite, SelectionBrush = Ink.Sun, SelectionOpacity=.6,
                VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0), MinWidth = 12
            };
            var field = new Border { Background = Ink.Brush("FFFEFA"), BorderBrush = Ink.Brush("C7C4B9"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                Padding = new Thickness(11,8,11,8), Child = edit };
            edit.GotKeyboardFocus += (_,__) => field.BorderBrush = Ink.Brush("CF9D12");
            edit.LostKeyboardFocus += (_,__) => field.BorderBrush = Ink.Brush("C7C4B9");
            DialogBody.Children.Add(field);
            edit.Focus();
            edit.SelectAll();
            return edit;
        }

        private StackPanel Footer()
        {
            var footer = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right,
                Orientation = Orientation.Horizontal, Margin = new Thickness(0,23,0,0) };
            DialogBody.Children.Add(footer);
            return footer;
        }

        private void Actions(string label, Action action)
        {
            var footer = Footer();
            var cancel = ButtonFor("取消",Dismiss);
            cancel.Margin = new Thickness(0,0,12,0);
            footer.Children.Add(cancel);
            footer.Children.Add(ButtonFor(label,action,"Primary"));
            _enterAction = action;
        }

        private void Confirm(string title, string question, string accept, Func<Task> action)
        {
            Panel(title);
            var message = Caption(question,15);
            message.LineHeight = 25;
            DialogBody.Children.Add(message);
            Actions(accept,async () =>
            {
                Dismiss();
                try { await action(); }
                catch (Exception ex) { Notify(Problem(ex),5500); }
            });
        }

        private void MenuChoice(string label,string key,Action action, bool enabled = true)
        {
            var panel = new DockPanel();
            var shortcut = Caption(key,13,true);
            DockPanel.SetDock(shortcut,Dock.Right);
            panel.Children.Add(shortcut);
            panel.Children.Add(Caption(label,15));
            var button = ButtonFor("",() => { Dismiss(); action(); });
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Height = 40;
            button.IsEnabled = enabled;
            button.Content = panel;
            DialogBody.Children.Add(button);
        }

        private void BookDialog()
        {
            if (_busy || _closing || OverlayOpen) return;
            Panel("我的日记");
            var name = Caption(_entry.FileName ?? _entry.Day.Key() + DayArchive.Extension,14,true);
            name.Margin = new Thickness(9,0,9,9);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.TextWrapping = TextWrapping.NoWrap;
            name.ToolTip = _book.DirectoryPath;
            DialogBody.Children.Add(name);
            MenuChoice("搜索日记","Ctrl + F",async () => await SearchDialog());
            MenuChoice("书写偏好","Ctrl + ,",SettingsDialog);
            DialogBody.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("Soft"),
                Margin = new Thickness(9,7,9,7) });
            MenuChoice("打开日记文件夹","", () => Reveal(_book.DirectoryPath));
            MenuChoice("导入日记文件","Ctrl + O",ChooseJournal);
            MenuChoice("重命名此篇","F2",RenameDialog, !_locked && (_entry.FileName != null || _dirty));
            MenuChoice("导出此篇的副本","Ctrl + Shift + S",async () => await ExportCopy(),!_locked && (_dirty || _entry.FileName != null));
            MenuChoice("恢复上一版","",RestoreDialog,_book.HasBackup(_entry.Day) && !_locked);
            MenuChoice("刷新日记本","F5",async () => await Reload());
            if (_book.Warnings.Length != 0)
                MenuChoice("查看无法读取的文件",_book.Warnings.Length + " 项",Warnings);
            MenuChoice("最小化窗口","",() => WindowState = WindowState.Minimized);
        }

        private void Warnings()
        {
            Panel("需要检查的日记",520);
            var scroll = new ScrollViewer { Content = Caption(string.Join("\n\n", _book.Warnings),14),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 265 };
            DialogBody.Children.Add(scroll);
            var footer = Footer();
            footer.Children.Add(ButtonFor("打开文件夹",() => { Dismiss(); Reveal(_book.DirectoryPath); },"Primary"));
        }

        private void RenameDialog()
        {
            if (_locked || (_entry.FileName == null && !_dirty)) { Notify("先写下文字或添加照片。"); return; }
            Panel("重命名日记");
            var edit = Field(Path.GetFileNameWithoutExtension(_entry.FileName ?? _entry.Day.Key()));
            edit.MaxLength = 110;
            var hint = Caption("保留 .dayJournal 扩展名和日记归属日期。",13,true);
            hint.Margin = new Thickness(0,10,0,0);
            DialogBody.Children.Add(hint);
            Actions("重命名",async () =>
            {
                string name;
                try { name = Notebook.SafeName(edit.Text); }
                catch (Exception ex) { hint.Text = Problem(ex); edit.Focus(); return; }
                Dismiss();
                await WithPage(async () =>
                {
                    if (!await SaveAsync(name)) return;
                    if (_entry.FileName == null) { Notify("请先写下内容。"); return; }
                    _entry = await Task.Run(() => _book.Rename(_entry,name));
                    PageDate.ToolTip = _entry.FileName + "\n点击定位到日记日期";
                    RefreshStatus();
                    Notify("文件名已更改为 " + _entry.FileName);
                },false);
            });
        }

        private void Reveal(string folder)
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = Notebook.LocalPath(folder), UseShellExecute = true, Verb = "open" });
            }
            catch (Exception ex) { Notify(Problem(ex)); }
        }

        private async Task ExportCopy()
        {
            if (_locked || (_entry.FileName == null && !_dirty)) { Notify("先写下文字或添加照片。"); return; }
            Entry? rescue = null;
            await WithPage(async () =>
            {
                await _saveGate.WaitAsync();
                try
                {
                    var snap = Snapshot();
                    var stamp = _now();
                    bool keepStamp = !_dirty;
                    string path;
                    try { path = await Task.Run(() => _book.Export(snap,stamp,keepStamp)); }
                    catch (Exception ex) when (snap.Photos.Count > 0 && snap.Text.Length > 0 &&
                        (ex is FileNotFoundException || ex is InvalidDataException || ex is ArchiveProblem))
                    {
                        rescue = new Entry(snap.Day,snap.Text,createdAt:snap.CreatedAt);
                        return;
                    }
                    Notify("副本已保存到 导出\\" + Path.GetFileName(path),5100);
                }
                finally { _saveGate.Release(); }
            },false);
            if (rescue != null)
            {
                Confirm("无法读取原照片","文件缺失或校验失败。可以把当前文字另存为不含照片的副本，原件和编辑中的内容都将保留。","导出正文",
                    () => WithPage(async () =>
                    {
                        var stamp = _now();
                        string path = await Task.Run(() => _book.Export(rescue,stamp));
                        Notify("正文已保存到 导出\\" + Path.GetFileName(path),6500);
                    },false));
            }
        }

        private void RestoreDialog()
        {
            Confirm("恢复上一版","将本页换回上次保存前的版本。当前版本会留作备份，可再次恢复。","恢复",
                () => WithPage(async () => { await BindPage(await Task.Run(() => _book.Restore(_entry))); Notify("已恢复上一版。"); }));
        }

        private async void ChooseJournal()
        {
            if (_busy || OverlayOpen) return;
            try
            {
                var picker = new OpenFileDialog
                {
                    Title="导入日记到本机日记本", Filter="Day Journal|*.dayJournal", CheckFileExists=true,
                    Multiselect=false, DereferenceLinks=false, RestoreDirectory=true
                };
                if (picker.ShowDialog(this) == true) await ImportFile(picker.FileName);
            }
            catch (Exception ex) { Notify(Problem(ex)); }
        }

        private Task ImportFile(string path) => WithPage(async () => await ShowTurn(await Task.Run(() => _book.Import(path))));

        private Task Reload() => WithPage(async () =>
        {
            await Task.Run(_book.Scan);
            try { await BindPage(await Task.Run(() => _book.Open(_entry.Day))); }
            catch (Exception problem)
            {
                await BindPage(new Entry(_entry.Day),true);
                Notify(Problem(problem),7000);
                return;
            }
            Notify(_book.Warnings.Length > 0 ? _book.Warnings[0] : "日记本已刷新。");
        });

        private void CloseProblem()
        {
            HidePicture();
            Panel("本页还未保存",490);
            DialogBody.Children.Add(Caption(_saveError ?? "无法写入日记文件。"));
            var footer = Footer();
            footer.Children.Add(ButtonFor("放弃修改并关闭",() =>
            {
                Dismiss();
                Confirm("放弃未保存的修改？","这会丢失本页还没有写入文件的内容。","放弃并关闭",() =>
                {
                    _canClose = true;
                    Close();
                    return Task.CompletedTask;
                });
            }));
            var export = ButtonFor("导出副本",async () => { Dismiss(); await ExportCopy(); });
            export.Margin = new Thickness(8,0,8,0);
            footer.Children.Add(export);
            footer.Children.Add(ButtonFor("继续编辑",Dismiss,"Primary"));
        }

        private void MonthDialog(int year)
        {
            Panel("选择月份",394);
            var head = new DockPanel { LastChildFill = true, Margin = new Thickness(0,0,0,12) };
            var previous = ButtonFor("‹",() => MonthDialog(year-1),"Icon");
            previous.FontSize=25; previous.IsEnabled = year>1;
            head.Children.Add(previous);
            var next = ButtonFor("›",() => MonthDialog(year+1),"Icon");
            next.FontSize=25; next.IsEnabled = year<9999;
            DockPanel.SetDock(next,Dock.Right); head.Children.Add(next);
            var label = ButtonFor(year.ToString(JournalDate.Invariant)+" 年",DateDialog);
            label.FontSize = 18;
            label.ToolTip = "输入完整日期";
            head.Children.Add(label);
            DialogBody.Children.Add(head);
            var months = new System.Windows.Controls.Primitives.UniformGrid { Rows=3, Columns=4 };
            for (int i=1; i<=12; i++)
            {
                int m = i;
                var b = ButtonFor(i+" 月",() =>
                {
                    Dismiss();
                    ShowMonth(new DateTime(year,m,1));
                },_month.Year == year && _month.Month == i ? "Primary" : "Action");
                b.Height = 45; b.Margin = new Thickness(3); b.Padding = new Thickness(2);
                months.Children.Add(b);
            }
            DialogBody.Children.Add(months);
            var go = ButtonFor("输入日期跳转…",DateDialog);
            go.HorizontalAlignment = HorizontalAlignment.Center; go.Margin=new Thickness(0,12,0,0);
            DialogBody.Children.Add(go);
        }

        private void DateDialog()
        {
            Panel("跳至日期",390);
            var edit = Field(_entry.Day.Key());
            var hint = Caption("例如 2026-01-01",13,true);
            hint.Margin = new Thickness(0,8,0,0);
            DialogBody.Children.Add(hint);
            Actions("翻到这一天",async () =>
            {
                if (!DateTime.TryParseExact(edit.Text.Trim(),new[] { "yyyy-M-d","yyyy-MM-dd","yyyy/M/d","yyyyMMdd" },
                    JournalDate.Invariant,System.Globalization.DateTimeStyles.None,out var target))
                { hint.Text = "请输入有效日期，例如 2026-01-01。"; return; }
                Dismiss();
                await NavigateAsync(target);
            });
        }

        private async Task SearchDialog()
        {
            await WithPage(() =>
            {
                Panel("搜索日记",535);
                var field = Field("");
                var hint = Caption("输入正文、文件名或日期",13,true);
                hint.Margin = new Thickness(1,9,0,9);
                DialogBody.Children.Add(hint);
                var results = new StackPanel();
                var list = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 260, Content = results };
                DialogBody.Children.Add(list);
                async void Update(object? _, EventArgs __)
                {
                    _searchCancel?.Cancel();
                    var tokenSource = _searchCancel = new CancellationTokenSource();
                    CancellationToken token = tokenSource.Token;
                    string term = field.Text;
                    _enterAction = null;
                    try
                    {
                        if (!string.IsNullOrEmpty(term)) await Task.Delay(210,token);
                        var hits = await Task.Run(() => _book.Search(term,token),token);
                        if (token.IsCancellationRequested) return;
                        results.Children.Clear();
                        list.ScrollToHome();
                        hint.Text = term.Length == 0 ? "最近日记   ·   输入正文、文件名或日期" :
                            hits.Count == 0 ? "没有匹配的日记" : hits.Count >= 100 ? "显示最近的 100 条结果" : hits.Count+" 条结果";
                        foreach (var hit in hits)
                        {
                            async void Pick() { Dismiss(); await NavigateAsync(hit.Date); }
                            _enterAction ??= Pick;
                            var row = ButtonFor("",Pick);
                            row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                            row.Padding = new Thickness(10,8,10,8);
                            var stack = new StackPanel();
                            var day = Caption(hit.Label,15);
                            stack.Children.Add(day);
                            var excerpt = Caption(hit.Excerpt,14,true);
                            excerpt.Margin = new Thickness(0,4,0,0);
                            excerpt.TextTrimming = TextTrimming.CharacterEllipsis;
                            excerpt.TextWrapping = TextWrapping.NoWrap;
                            stack.Children.Add(excerpt);
                            row.Content = stack;
                            results.Children.Add(row);
                        }
                    }
                    catch(OperationCanceledException) { }
                    catch(Exception ex) { if (!token.IsCancellationRequested) hint.Text = Problem(ex); }
                }
                field.TextChanged += Update;
                Update(null,EventArgs.Empty);
                return Task.CompletedTask;
            });
        }

        private void SettingsDialog()
        {
            Panel("书写偏好",458);
            void Rebuild()
            {
                ApplyType();
                SettingsDialog();
            }
            StackPanel Row(string title)
            {
                var host = new DockPanel { Margin = new Thickness(0,4,0,8) };
                var caption = Caption(title,15); caption.Width = 105;
                host.Children.Add(caption);
                var items = new StackPanel { Orientation = Orientation.Horizontal };
                host.Children.Add(items);
                DialogBody.Children.Add(host);
                return items;
            }
            var fonts = Row("中文字体");
            for (int i=0; i<JournalFonts.Body.Length; i++)
            {
                int index = i;
                var chip = ButtonFor(JournalFonts.Body[i].Label,() => { _preferences.ChineseFont = index; Rebuild(); },
                    i == _preferences.ChineseFont ? "Primary" : "Action");
                chip.Margin = new Thickness(0,0,8,0);
                chip.Padding = new Thickness(14,7,14,7);
                chip.FontFamily = JournalFonts.Body[i].Family; chip.FontSize = 16;
                fonts.Children.Add(chip);
            }
            var sizing = Row("文字大小");
            var smaller = ButtonFor("−",() => { _preferences.Size = Math.Max(16,_preferences.Size-2); Rebuild(); },"Subtle");
            smaller.FontSize = 16;
            var bigger = ButtonFor("+",() => { _preferences.Size = Math.Min(30,_preferences.Size+2); Rebuild(); },"Subtle");
            var number = Caption(_preferences.Size.ToString(),16); number.TextAlignment=TextAlignment.Center; number.Width=54;
            sizing.Children.Add(smaller); sizing.Children.Add(number); sizing.Children.Add(bigger);
            void Option(string title, bool active, Action<bool> setter)
            {
                var check = new CheckBox { Content = title, IsChecked = active, Foreground = Ink.Graphite, FontSize = 15,
                    VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(1,8,0,7) };
                check.Click += (_,__) => { setter(check.IsChecked == true); ApplyType(); };
                DialogBody.Children.Add(check);
            }
            Option("显示纸张横线",_preferences.Rules,v => _preferences.Rules = v);
            Option("开本与翻页动画",_preferences.Animate,v => _preferences.Animate = v);
            var detail = Caption("英文和数字使用黑体。停笔约 1.5 秒后自动保存。长边超过 4096 像素的图片会等比缩小。日记仅保存在本机，文件未加密。",14,true);
            detail.LineHeight = 22; detail.Margin = new Thickness(0,12,0,0);
            DialogBody.Children.Add(detail);
            var footer = Footer();
            var keys = ButtonFor("快捷键",Shortcuts);
            keys.Margin = new Thickness(0,0,10,0);
            footer.Children.Add(keys);
            footer.Children.Add(ButtonFor("完成",Dismiss,"Primary"));
            _dismissed = () =>
            {
                try { _preferences.Save(_book.StatePath); }
                catch (Exception ex) { Notify("偏好设置未保存。" + Problem(ex)); }
            };
        }

        private void Shortcuts()
        {
            Panel("快捷键",440);
            foreach (var row in new[] { ("日记本菜单 / 书写偏好","F10 / Ctrl + ,"),
                ("保存 / 保存并关闭","Ctrl + S / Alt + F4"),("重命名此篇","F2"),("搜索","Ctrl + F"),
                ("前一天 / 后一天","Alt + ← / →"),("今天 / 跳至日期","Ctrl + T / G"),
                ("添加照片 / 粘贴截图","Ctrl + P / V"),("加粗 / 斜体（Markdown）","Ctrl + B / I"),
                ("导入 / 导出副本","Ctrl + O / Ctrl + Shift + S"),("跳过动画 / 返回","Esc") })
            {
                var line = new DockPanel { Margin=new Thickness(0,6,0,6) };
                var right=Caption(row.Item2,14,true);
                DockPanel.SetDock(right,Dock.Right);
                line.Children.Add(right);
                line.Children.Add(Caption(row.Item1,14.5));
                DialogBody.Children.Add(line);
            }
            Footer().Children.Add(ButtonFor("返回",SettingsDialog,"Primary"));
        }

        private void MarkText(string mark)
        {
            if (_locked) return;
            int start = Editor.SelectionStart, length = Editor.SelectionLength;
            Editor.SelectedText = mark + Editor.SelectedText + mark;
            Editor.Select(start + mark.Length,length);
            Editor.Focus();
        }

        private async void OnKeys(object sender, KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            var mods = Keyboard.Modifiers;
            if (_turn.Running)
            {
                if (key == Key.Escape || key == Key.Space || key == Key.Return) { e.Handled = true; _turn.Skip(); }
                return;
            }
            if (_busy || _closing) return;
            if (Lightbox.IsVisible)
            {
                if (key == Key.Escape) { e.Handled = true; HidePicture(); }
                else if (key == Key.Left || key == Key.Right) { e.Handled = true; await ShowPicture(_photoIndex + (key==Key.Left ? -1 : 1)); }
                else if (key == Key.Delete) { e.Handled = true; ConfirmRemove(); }
                return;
            }
            if (Veil.IsVisible)
            {
                if (key == Key.Escape) { e.Handled = true; Dismiss(); }
                else if (key == Key.Return && Keyboard.FocusedElement is TextBox && _enterAction != null)
                { e.Handled = true; _enterAction(); }
                return;
            }

            if (mods == ModifierKeys.Control)
            {
                switch (key)
                {
                    case Key.S: e.Handled = true; await SaveNow(); break;
                    case Key.O: e.Handled = true; ChooseJournal(); break;
                    case Key.F: e.Handled = true; await SearchDialog(); break;
                    case Key.OemComma: e.Handled = true; SettingsDialog(); break;
                    case Key.G: e.Handled = true; DateDialog(); break;
                    case Key.T: e.Handled = true; await NavigateAsync(_now().Date); break;
                    case Key.P: e.Handled = true; ChoosePhotos(); break;
                    case Key.B: e.Handled = true; MarkText("**"); break;
                    case Key.I: e.Handled = true; MarkText("*"); break;
                    case Key.V: e.Handled = TryPastePhoto(); break;
                }
            }
            else if (mods == ModifierKeys.Alt && (key == Key.Left || key == Key.Right))
            {
                e.Handled = true;
                await NavigateAsync(_entry.Day.Step(key == Key.Left ? -1 : 1));
            }
            else if (mods == (ModifierKeys.Control|ModifierKeys.Shift) && key == Key.S)
            { e.Handled = true; await ExportCopy(); }
            else if (key == Key.F2) { e.Handled = true; RenameDialog(); }
            else if (key == Key.F5) { e.Handled = true; await Reload(); }
            else if (key == Key.F10 && mods == ModifierKeys.None) { e.Handled = true; BookDialog(); }
        }
    }
}
