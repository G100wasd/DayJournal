using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace DayJournal.Design
{
    internal sealed class DayCell : ButtonBase
    {
        private static readonly Brush Muted = Ink.Brush("9C9B95");
        private static readonly Brush Current = Ink.Brush("252520");
        private static readonly Brush Hover = Ink.Brush("E8E7DE");
        private static readonly Brush Mark = Ink.Brush("736246");
        private static readonly Brush Dot = Ink.Brush("383630");
        private static readonly Brush Alert = Ink.Brush("A15230");
        private static readonly Pen Today = Ink.Line("D6A527",1.6);
        public readonly DateTime Date;
        private readonly bool _selected, _today, _inMonth, _marked, _blocked;

        public DayCell(DateTime date, bool inMonth, bool selected, bool today, bool marked, bool blocked)
        {
            Date = date;
            _selected=selected; _today=today; _inMonth=inMonth; _marked=marked; _blocked=blocked;
            Cursor = Cursors.Hand;
            string description = date.PageLabel() + (today ? "，今天" : "") +
                (blocked ? "，文件需要检查" : marked ? "，有日记" : "");
            ToolTip = description;
            System.Windows.Automation.AutomationProperties.SetName(this,description);
            IsTabStop = selected;
        }

        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.Property == IsMouseOverProperty || e.Property == IsPressedProperty || e.Property == IsKeyboardFocusedProperty)
                InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            double radius = Math.Min(20, ActualHeight/2-1.8);
            double x = ActualWidth/2, y = ActualHeight/2;
            if (_selected || _today || IsMouseOver || IsKeyboardFocused)
            {
                var fill = _selected ? Ink.Sun : (IsMouseOver || IsKeyboardFocused) ? Hover : Brushes.Transparent;
                dc.DrawEllipse(fill, _today && !_selected ? Today : null, new Point(x,y),radius,radius);
            }
            var run = new FormattedText(Date.Day.ToString(JournalDate.Invariant),JournalDate.Invariant,
                FlowDirection.LeftToRight,JournalFonts.Regular,19,
                _inMonth || _selected || _today ? Current : Muted,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(run,new Point(x-run.Width/2, y-run.Height/2-1.25));
            if (_marked || _blocked)
                dc.DrawEllipse(_blocked ? Alert : _selected ? Dot : _inMonth ? Mark : Muted,null,new Point(x,y+12.3),2.12,2.12);
        }
    }

    // Keep baselines locked to the paper when the TextBox scrolls by fractional line heights.
    public sealed class Ruling : FrameworkElement
    {
        internal double Pitch = 36;
        internal double Offset;
        private static readonly Pen Rule = Ink.Line("BBD6D5CC",.95);
        protected override void OnRender(DrawingContext dc)
        {
            double h = Math.Max(12,Pitch);
            double start = h - (Offset % h) - .9;
            for (double y=start; y<=ActualHeight; y+=h)
                if (y > 0) dc.Line(Rule,0,y,ActualWidth,y);
        }
    }
}
