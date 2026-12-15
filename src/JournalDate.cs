using System;
using System.Collections.Generic;
using System.Globalization;

namespace DayJournal
{
    internal static class JournalDate
    {
        public static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        public static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");
        public static readonly DateTime First = new DateTime(1, 1, 1);
        public static readonly DateTime Last = new DateTime(9999, 12, 31);

        public static string Key(this DateTime date) => date.ToString("yyyy-MM-dd", Invariant);
        public static DateTime Month(this DateTime date) => new DateTime(date.Year, date.Month, 1);
        public static string MonthLabel(this DateTime date) => date.ToString("yyyy 年 M 月", Chinese);
        public static string PageLabel(this DateTime date) => date.ToString("yyyy 年 M 月 d 日   dddd", Chinese);
        public static string ShortStamp(this DateTimeOffset stamp) => stamp.ToString("MMM dd", Invariant).ToUpperInvariant();
        public static string WeekStamp(this DateTimeOffset stamp) => stamp.ToString("ddd  yyyy", Invariant).ToUpperInvariant();
        public static bool TryKey(string key, out DateTime date) => DateTime.TryParseExact(key, "yyyy-MM-dd",
            Invariant, DateTimeStyles.None, out date);

        public static DateTime Step(this DateTime day, int delta)
        {
            double offset = Math.Max((First - day.Date).TotalDays, Math.Min(delta, (Last - day.Date).TotalDays));
            return day.Date.AddDays(offset);
        }

        public static DateTime StepMonth(this DateTime date, int delta)
        {
            int month = (date.Year - 1) * 12 + date.Month - 1;
            return date.Month().AddMonths(Math.Max(-month, Math.Min(delta, 9999 * 12 - 1 - month)));
        }

        // A Monday-first calendar. Blank boundary cells avoid overflowing DateTime.
        public static IEnumerable<DateTime?> Grid(this DateTime month)
        {
            DateTime first = month.Month();
            int lead = ((int)first.DayOfWeek + 6) % 7;
            int days = DateTime.DaysInMonth(first.Year, first.Month);
            int cells = lead + days > 35 ? 42 : 35;
            for (int i = 0; i < cells; i++)
            {
                long t = first.Ticks + (i - lead) * TimeSpan.TicksPerDay;
                yield return t >= First.Ticks && t <= Last.Ticks ? new DateTime(t) : (DateTime?)null;
            }
        }

        public static int CountCharacters(string text)
        {
            int count = 0;
            var iterator = StringInfo.GetTextElementEnumerator(text);
            while (iterator.MoveNext())
                if (!char.IsWhiteSpace(text, iterator.ElementIndex)) count++;
            return count;
        }
    }
}
