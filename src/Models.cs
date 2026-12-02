using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace BasisWidget
{
    public static class MonotonicClock
    {
        private static readonly Stopwatch Sw = Stopwatch.StartNew();

        public static long ElapsedMs
        {
            get { return Sw.ElapsedMilliseconds; }
        }
    }

    public enum DockEdge
    {
        None = 0,
        Left = 1,
        Right = 2,
        Top = 3
    }

    public sealed class Quote
    {
        public double Price;
        public double? Previous;
        public double? Change;
        public double? ChangePct;
        public DateTime Stamp; // Asia/Shanghai wall-clock time
        public string Source;

        public static Quote Create(double? price, double? previous, DateTime stamp, string source)
        {
            if (!price.HasValue || double.IsNaN(price.Value) || double.IsInfinity(price.Value) || price.Value <= 0)
                return null;
            double p = price.Value;
            double? prev = (previous.HasValue && !double.IsNaN(previous.Value) && !double.IsInfinity(previous.Value) && previous.Value > 0)
                ? previous
                : null;
            double? chg = prev.HasValue ? (double?)(p - prev.Value) : null;
            double? pct = (chg.HasValue && prev.HasValue && prev.Value > 0) ? (double?)(chg.Value / prev.Value * 100.0) : null;
            Quote q = new Quote();
            q.Price = p;
            q.Previous = prev;
            q.Change = chg;
            q.ChangePct = pct;
            q.Stamp = stamp;
            q.Source = source ?? "";
            return q;
        }
    }

    public sealed class TableGroup
    {
        public string Name;
        public string Code;
        public string PriceText;
        public string ChangePctText;
        public double? ChangePctValue;
        public string StatusOrTimeText;
        public bool StatusWarn;
        public string ToolTipText;
        public List<TableRowItem> Rows = new List<TableRowItem>();
    }

    public sealed class TableRowItem
    {
        public string Code;
        public bool HighlightCode;
        public string PriceText;
        public string ChangePctText;
        public double? ChangePctValue;
        public string DaysText;
        public string BasisText;
        public string AnnualText;
        public bool NearDelivery;
        public bool ShowWarnDot;
        public string ToolTipText;
        public string DaysToolTip;
        public string AnnualToolTip;
    }

    public sealed class BasisSnapshotView
    {
        public string TradeDate;
        public string Mode;
        public bool IsLive;
        public bool HasError;
        public string ErrorMessage;
        public int NextRefreshMs;
        public List<TableGroup> Groups = new List<TableGroup>();
    }

    public sealed class WidgetSettings
    {
        public double? X;
        public double? Y;
        public string Edge = "right";
        public double Opacity = 0.96;
        public bool AlwaysOnTop = true;
        public bool Pinned = false;

        public DockEdge GetDockEdge()
        {
            if (string.Equals(Edge, "left", StringComparison.OrdinalIgnoreCase)) return DockEdge.Left;
            if (string.Equals(Edge, "right", StringComparison.OrdinalIgnoreCase)) return DockEdge.Right;
            if (string.Equals(Edge, "top", StringComparison.OrdinalIgnoreCase)) return DockEdge.Top;
            return DockEdge.None;
        }

        public void SetDockEdge(DockEdge edge)
        {
            if (edge == DockEdge.Left) Edge = "left";
            else if (edge == DockEdge.Right) Edge = "right";
            else if (edge == DockEdge.Top) Edge = "top";
            else Edge = "none";
        }
    }

    public static class AppPaths
    {
        public static string DataDir
        {
            get
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string dir = Path.Combine(local, "FuturesBasisWidget");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string CacheDir
        {
            get
            {
                string dir = Path.Combine(DataDir, "basis_cache");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string SettingsPath
        {
            get { return Path.Combine(DataDir, "basis_widget_native.json"); }
        }
    }

    public static class SettingsStore
    {
        public static WidgetSettings Load()
        {
            try
            {
                string path = AppPaths.SettingsPath;
                if (!File.Exists(path)) return new WidgetSettings();
                string raw = File.ReadAllText(path, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                WidgetSettings s = ser.Deserialize<WidgetSettings>(raw);
                if (s == null) return new WidgetSettings();
                if (double.IsNaN(s.Opacity) || s.Opacity < 0.55) s.Opacity = 0.55;
                if (s.Opacity > 1.0) s.Opacity = 1.0;
                return s;
            }
            catch
            {
                return new WidgetSettings();
            }
        }

        public static void Save(WidgetSettings s)
        {
            try
            {
                if (s.Opacity < 0.55) s.Opacity = 0.55;
                if (s.Opacity > 1.0) s.Opacity = 1.0;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                string json = ser.Serialize(s);
                string path = AppPaths.SettingsPath;
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch
            {
            }
        }
    }

    public static class Formatting
    {
        public static string FormatNumber(double? value, int digits, bool signed, string suffix)
        {
            if (!value.HasValue || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
                return "—";
            double rounded = Math.Round(value.Value, digits, MidpointRounding.AwayFromZero);
            if (Math.Abs(rounded) < Math.Pow(10, -(digits + 1))) rounded = 0.0;
            string sign = (signed && rounded > 0) ? "+" : "";
            return sign + rounded.ToString("F" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) + (suffix ?? "");
        }

        public static string FormatTimestamp(DateTime dt)
        {
            return dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        public static string FormatClock(DateTime dt)
        {
            return dt.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        }

        public static double? ParsePositive(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            double val;
            if (!double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out val))
                return null;
            if (double.IsNaN(val) || double.IsInfinity(val) || val <= 0)
                return null;
            return val;
        }
    }

    public static class MarketCalendar
    {
        private static readonly TimeZoneInfo ChinaZone = ResolveChinaZone();

        // 2025/2026/2027 法定节假日（依据国办公布的年度放假安排）
        private static readonly HashSet<DateTime> Holidays = BuildHolidays();
        private static readonly HashSet<int> CoveredYears = new HashSet<int>(new int[] { 2025, 2026, 2027 });

        private static TimeZoneInfo ResolveChinaZone()
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById("China Standard Time"); }
            catch { return TimeZoneInfo.CreateCustomTimeZone("CST", TimeSpan.FromHours(8), "China Standard Time", "China Standard Time"); }
        }

        public static DateTime NowShanghai()
        {
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, ChinaZone);
        }

        public static DateTime FromUnixSeconds(long seconds)
        {
            DateTime utc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds);
            return TimeZoneInfo.ConvertTimeFromUtc(utc, ChinaZone);
        }

        private static HashSet<DateTime> BuildHolidays()
        {
            HashSet<DateTime> set = new HashSet<DateTime>();
            string[] dates = new string[]
            {
                // 2025
                "2025-01-01",
                "2025-01-28","2025-01-29","2025-01-30","2025-01-31","2025-02-03","2025-02-04",
                "2025-04-04","2025-05-01","2025-05-02","2025-05-05","2025-06-02",
                "2025-10-01","2025-10-02","2025-10-03","2025-10-06","2025-10-07","2025-10-08",
                // 2026
                "2026-01-01","2026-01-02",
                "2026-02-16","2026-02-17","2026-02-18","2026-02-19","2026-02-20","2026-02-23",
                "2026-04-06",
                "2026-05-01","2026-05-04","2026-05-05",
                "2026-06-19",
                "2026-09-25",
                "2026-10-01","2026-10-02","2026-10-05","2026-10-06","2026-10-07",
                // 2027（国办发明电〔2026〕10号）
                "2027-01-01","2027-01-02","2027-01-03",
                "2027-02-05","2027-02-06","2027-02-07","2027-02-08","2027-02-09","2027-02-10","2027-02-11","2027-02-12","2027-02-13",
                "2027-04-03","2027-04-04","2027-04-05",
                "2027-05-01","2027-05-02","2027-05-03","2027-05-04","2027-05-05",
                "2027-06-09",
                "2027-09-15",
                "2027-10-01","2027-10-02","2027-10-03","2027-10-04","2027-10-05","2027-10-06","2027-10-07"
            };
            for (int i = 0; i < dates.Length; i++)
            {
                set.Add(DateTime.ParseExact(dates[i], "yyyy-MM-dd", CultureInfo.InvariantCulture));
            }
            return set;
        }

        public static bool IsYearCovered(int year)
        {
            return CoveredYears.Contains(year);
        }

        public static bool IsTradingDay(DateTime day)
        {
            DateTime d = day.Date;
            if (d.DayOfWeek == DayOfWeek.Saturday || d.DayOfWeek == DayOfWeek.Sunday)
                return false;
            return !Holidays.Contains(d);
        }

        public static DateTime AdjacentTradingDay(DateTime day, int step)
        {
            DateTime d = day.Date.AddDays(step);
            while (!IsTradingDay(d))
                d = d.AddDays(step);
            return d;
        }

        public static bool NightEnabled(DateTime day)
        {
            DateTime nextWeekday = day.Date.AddDays(1);
            while (nextWeekday.DayOfWeek == DayOfWeek.Saturday || nextWeekday.DayOfWeek == DayOfWeek.Sunday)
                nextWeekday = nextWeekday.AddDays(1);
            return IsTradingDay(day) && IsTradingDay(nextWeekday);
        }

        public static DateTime IndexDeliveryDate(int year, int month, out bool estimated)
        {
            DateTime first = new DateTime(year, month, 1);
            int daysToFriday = ((int)DayOfWeek.Friday - (int)first.DayOfWeek + 7) % 7;
            DateTime thirdFriday = first.AddDays(daysToFriday + 14);
            DateTime day = thirdFriday;
            while (IsYearCovered(day.Year))
            {
                if (IsTradingDay(day))
                {
                    estimated = false;
                    return day;
                }
                day = day.AddDays(1);
            }
            estimated = true;
            return thirdFriday;
        }

        public static string[] IronContracts(DateTime day)
        {
            List<string> list = new List<string>();
            int[] targetMonths = new int[] { 1, 5, 9 };
            for (int y = day.Year; y <= day.Year + 2 && list.Count < 3; y++)
            {
                for (int i = 0; i < targetMonths.Length && list.Count < 3; i++)
                {
                    DateTime first = new DateTime(y, targetMonths[i], 1);
                    if (first > day.Date)
                    {
                        list.Add(string.Format(CultureInfo.InvariantCulture, "I{0:00}{1:00}", y % 100, targetMonths[i]));
                    }
                }
            }
            return list.ToArray();
        }

        public static DateTime PersonalHoldingDeadline(string code, out bool estimated)
        {
            int year = 2000 + int.Parse(code.Substring(1, 2), CultureInfo.InvariantCulture);
            int month = int.Parse(code.Substring(3, 2), CultureInfo.InvariantCulture);
            DateTime deliveryMonth = new DateTime(year, month, 1);
            DateTime deadline = AdjacentTradingDay(deliveryMonth, -1);
            DateTime monthEnd = deliveryMonth.AddDays(-1);
            estimated = (!IsYearCovered(deadline.Year)) || (!IsYearCovered(monthEnd.Year));
            return deadline;
        }
    }
}
