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

    public static class BasisCatalog
    {
        public static readonly string[] AllSymbols = new string[] { "IH", "IF", "IC", "IM", "I", "M" };
        public static readonly string[] IndexSymbols = new string[] { "IH", "IF", "IC", "IM" };
        public static readonly string[] DefaultSymbols = new string[] { "IC", "IM", "I" };

        public static bool IsIndexSymbol(string sym)
        {
            if (string.IsNullOrWhiteSpace(sym)) return false;
            string normalized = sym.Trim().ToUpperInvariant();
            for (int i = 0; i < IndexSymbols.Length; i++)
            {
                if (IndexSymbols[i] == normalized) return true;
            }
            return false;
        }

        public static List<string> NormalizeEnabled(IEnumerable<string> raw)
        {
            HashSet<string> picked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (raw != null)
            {
                foreach (string item in raw)
                {
                    if (!string.IsNullOrWhiteSpace(item))
                        picked.Add(item.Trim().ToUpperInvariant());
                }
            }

            List<string> result = new List<string>();
            for (int i = 0; i < AllSymbols.Length; i++)
            {
                if (picked.Contains(AllSymbols[i]))
                    result.Add(AllSymbols[i]);
            }

            if (result.Count == 0)
            {
                for (int i = 0; i < DefaultSymbols.Length; i++)
                    result.Add(DefaultSymbols[i]);
            }
            return result;
        }
    }

    public sealed class WidgetSettings
    {
        public double? X;
        public double? Y;
        public string Edge = "right";
        public double Opacity = 1.00;
        public bool AlwaysOnTop = true;
        public bool Pinned = false;
        public List<string> EnabledSymbols;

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

        public List<string> GetEnabledSymbols()
        {
            return BasisCatalog.NormalizeEnabled(EnabledSymbols);
        }

        public bool IsSymbolEnabled(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol)) return false;
            string target = symbol.Trim().ToUpperInvariant();
            List<string> enabled = GetEnabledSymbols();
            for (int i = 0; i < enabled.Count; i++)
            {
                if (enabled[i] == target) return true;
            }
            return false;
        }

        public void SetEnabledSymbols(IEnumerable<string> symbols)
        {
            EnabledSymbols = BasisCatalog.NormalizeEnabled(symbols);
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

        public static string HolidayCachePath
        {
            get { return Path.Combine(DataDir, "holidays_cache.json"); }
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
                if (s == null) return;
                if (double.IsNaN(s.Opacity) || s.Opacity < 0.55) s.Opacity = 0.55;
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

    internal sealed class HolidayCacheData
    {
        public Dictionary<string, List<string>> Years = new Dictionary<string, List<string>>();
        public Dictionary<string, string> LastChecked = new Dictionary<string, string>();
    }

    public static class MarketCalendar
    {
        private static readonly TimeZoneInfo ChinaZone = ResolveChinaZone();
        private static readonly object CalendarLock = new object();

        // 2025/2026/2027 法定节假日（依据国办公布的年度放假安排）
        private static readonly HashSet<int> BuiltinYears = new HashSet<int>(new int[] { 2025, 2026, 2027 });
        private static readonly HashSet<DateTime> BuiltinHolidays = BuildHolidays();
        private static HashSet<DateTime> Holidays = new HashSet<DateTime>(BuiltinHolidays);
        private static HashSet<int> CoveredYears = new HashSet<int>(BuiltinYears);
        private static Dictionary<string, List<string>> CachedYears = new Dictionary<string, List<string>>();
        private static Dictionary<string, string> LastChecked = new Dictionary<string, string>();
        private static bool _cacheLoaded = false;
        private static string _cachePathOverride = null;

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

        private static string ActiveCachePath()
        {
            return !string.IsNullOrEmpty(_cachePathOverride) ? _cachePathOverride : AppPaths.HolidayCachePath;
        }

        // 供自测隔离本地缓存目录使用
        public static void ConfigureCachePathForTest(string path)
        {
            lock (CalendarLock)
            {
                _cachePathOverride = path;
                Holidays = new HashSet<DateTime>(BuiltinHolidays);
                CoveredYears = new HashSet<int>(BuiltinYears);
                CachedYears = new Dictionary<string, List<string>>();
                LastChecked = new Dictionary<string, string>();
                _cacheLoaded = false;
            }
        }

        private static bool IsAcceptableHolidayDate(DateTime dt, int year)
        {
            return dt.Year == year || (dt.Year == year - 1 && dt.Month == 12 && dt.Day >= 29);
        }

        private static List<DateTime> ValidateYearDates(IEnumerable<DateTime> rawDates, int year)
        {
            if (rawDates == null || year < 2025 || year > 2100) return null;
            HashSet<DateTime> dedup = new HashSet<DateTime>();
            int inYearCount = 0;
            foreach (DateTime item in rawDates)
            {
                DateTime d = item.Date;
                if (!IsAcceptableHolidayDate(d, year)) continue;
                if (dedup.Add(d) && d.Year == year) inYearCount++;
            }
            if (inYearCount < 10) return null;
            List<DateTime> sorted = new List<DateTime>(dedup);
            sorted.Sort();
            return sorted;
        }

        public static List<DateTime> ParseHolidayCnJson(string json, int expectedYear)
        {
            if (string.IsNullOrWhiteSpace(json) || expectedYear < 2025 || expectedYear > 2100)
                return null;
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 2 * 1024 * 1024;
                Dictionary<string, object> root = ser.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null || !root.ContainsKey("year") || !root.ContainsKey("days"))
                    return null;
                int parsedYear;
                if (!int.TryParse(Convert.ToString(root["year"], CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedYear))
                    return null;
                if (parsedYear != expectedYear) return null;

                object[] days = root["days"] as object[];
                if (days == null || days.Length == 0) return null;

                List<DateTime> dates = new List<DateTime>();
                for (int i = 0; i < days.Length; i++)
                {
                    Dictionary<string, object> entry = days[i] as Dictionary<string, object>;
                    if (entry == null || !entry.ContainsKey("date") || !entry.ContainsKey("isOffDay")) continue;
                    // 仅采纳法定放假日（isOffDay=true）；调休周末上班日（isOffDay=false）股市期市照常休市
                    if (!(entry["isOffDay"] is bool) || !((bool)entry["isOffDay"])) continue;
                    string dateStr = Convert.ToString(entry["date"], CultureInfo.InvariantCulture);
                    DateTime dt;
                    if (!DateTime.TryParseExact(dateStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                        continue;
                    if (IsAcceptableHolidayDate(dt, expectedYear))
                        dates.Add(dt.Date);
                }
                return ValidateYearDates(dates, expectedYear);
            }
            catch
            {
                return null;
            }
        }

        private static void EnsureCacheLoadedLocked()
        {
            if (_cacheLoaded) return;
            _cacheLoaded = true;
            try
            {
                string path = ActiveCachePath();
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
                string raw = File.ReadAllText(path, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                HolidayCacheData data = ser.Deserialize<HolidayCacheData>(raw);
                if (data == null) return;
                if (data.LastChecked != null)
                {
                    foreach (KeyValuePair<string, string> kv in data.LastChecked)
                    {
                        if (!string.IsNullOrEmpty(kv.Key) && !string.IsNullOrEmpty(kv.Value))
                            LastChecked[kv.Key] = kv.Value;
                    }
                }
                if (data.Years != null)
                {
                    foreach (KeyValuePair<string, List<string>> kv in data.Years)
                    {
                        int year;
                        if (!int.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out year))
                            continue;
                        if (BuiltinYears.Contains(year) || kv.Value == null) continue;
                        List<DateTime> parsed = new List<DateTime>();
                        for (int i = 0; i < kv.Value.Count; i++)
                        {
                            DateTime dt;
                            if (DateTime.TryParseExact(kv.Value[i], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                                parsed.Add(dt.Date);
                        }
                        List<DateTime> valid = ValidateYearDates(parsed, year);
                        if (valid == null) continue;
                        List<string> normalized = new List<string>(valid.Count);
                        for (int i = 0; i < valid.Count; i++)
                        {
                            Holidays.Add(valid[i]);
                            normalized.Add(valid[i].ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                        }
                        CoveredYears.Add(year);
                        CachedYears[kv.Key] = normalized;
                    }
                }
            }
            catch
            {
            }
        }

        private static void SaveCacheLocked()
        {
            try
            {
                string path = ActiveCachePath();
                if (string.IsNullOrEmpty(path)) return;
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                HolidayCacheData data = new HolidayCacheData();
                data.Years = CachedYears;
                data.LastChecked = LastChecked;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                string json = ser.Serialize(data);
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch
            {
            }
        }

        public static List<int> GetTargetYears(DateTime now)
        {
            List<int> years = new List<int>();
            if (now.Month == 1 && now.Year - 1 >= 2025)
                years.Add(now.Year - 1);
            years.Add(now.Year);
            if (now.Month >= 11)
                years.Add(now.Year + 1);
            return years;
        }

        public static List<int> GetYearsNeedingFetch(DateTime now, bool force)
        {
            lock (CalendarLock)
            {
                EnsureCacheLoadedLocked();
                List<int> targets = GetTargetYears(now);
                List<int> pending = new List<int>();
                for (int i = 0; i < targets.Count; i++)
                {
                    int y = targets[i];
                    if (CoveredYears.Contains(y)) continue;
                    if (!force)
                    {
                        double cooldownHours = (y > now.Year) ? 168.0 : 24.0;
                        string key = y.ToString(CultureInfo.InvariantCulture);
                        string checkedIso;
                        DateTime lastDt;
                        if (LastChecked.TryGetValue(key, out checkedIso)
                            && DateTime.TryParseExact(checkedIso, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out lastDt)
                            && (now - lastDt).TotalHours >= 0.0
                            && (now - lastDt).TotalHours < cooldownHours)
                        {
                            continue;
                        }
                    }
                    pending.Add(y);
                }
                return pending;
            }
        }

        public static void MarkYearChecked(int year, DateTime now)
        {
            lock (CalendarLock)
            {
                EnsureCacheLoadedLocked();
                LastChecked[year.ToString(CultureInfo.InvariantCulture)] = Formatting.FormatTimestamp(now);
                SaveCacheLocked();
            }
        }

        public static bool MergeYearHolidays(int year, IEnumerable<DateTime> dates, DateTime now)
        {
            lock (CalendarLock)
            {
                EnsureCacheLoadedLocked();
                if (BuiltinYears.Contains(year)) return false;
                List<DateTime> valid = ValidateYearDates(dates, year);
                if (valid == null) return false;

                bool changed = !CoveredYears.Contains(year);
                List<string> normalized = new List<string>(valid.Count);
                for (int i = 0; i < valid.Count; i++)
                {
                    if (Holidays.Add(valid[i])) changed = true;
                    normalized.Add(valid[i].ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                }
                string key = year.ToString(CultureInfo.InvariantCulture);
                CoveredYears.Add(year);
                CachedYears[key] = normalized;
                LastChecked[key] = Formatting.FormatTimestamp(now);
                SaveCacheLocked();
                return changed;
            }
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
            lock (CalendarLock)
            {
                EnsureCacheLoadedLocked();
                return CoveredYears.Contains(year);
            }
        }

        private static bool IsTradingDayLocked(DateTime day)
        {
            DateTime d = day.Date;
            if (d.DayOfWeek == DayOfWeek.Saturday || d.DayOfWeek == DayOfWeek.Sunday)
                return false;
            return !Holidays.Contains(d);
        }

        public static bool IsTradingDay(DateTime day)
        {
            lock (CalendarLock)
            {
                EnsureCacheLoadedLocked();
                return IsTradingDayLocked(day);
            }
        }

        public static DateTime AdjacentTradingDay(DateTime day, int step)
        {
            lock (CalendarLock)
            {
                EnsureCacheLoadedLocked();
                DateTime d = day.Date.AddDays(step);
                while (!IsTradingDayLocked(d))
                    d = d.AddDays(step);
                return d;
            }
        }

        public static bool NightEnabled(DateTime day)
        {
            lock (CalendarLock)
            {
                EnsureCacheLoadedLocked();
                DateTime nextWeekday = day.Date.AddDays(1);
                while (nextWeekday.DayOfWeek == DayOfWeek.Saturday || nextWeekday.DayOfWeek == DayOfWeek.Sunday)
                    nextWeekday = nextWeekday.AddDays(1);
                return IsTradingDayLocked(day) && IsTradingDayLocked(nextWeekday);
            }
        }

        public static DateTime IndexDeliveryDate(int year, int month, out bool estimated)
        {
            lock (CalendarLock)
            {
                EnsureCacheLoadedLocked();
                DateTime first = new DateTime(year, month, 1);
                int daysToFriday = ((int)DayOfWeek.Friday - (int)first.DayOfWeek + 7) % 7;
                DateTime thirdFriday = first.AddDays(daysToFriday + 14);
                DateTime day = thirdFriday;
                while (CoveredYears.Contains(day.Year))
                {
                    if (IsTradingDayLocked(day))
                    {
                        estimated = false;
                        return day;
                    }
                    day = day.AddDays(1);
                }
                estimated = true;
                return thirdFriday;
            }
        }

        public static string[] DceMainContracts(string prefix, DateTime day)
        {
            string sym = string.IsNullOrWhiteSpace(prefix) ? "I" : prefix.Trim().ToUpperInvariant();
            List<string> list = new List<string>();
            int[] targetMonths = new int[] { 1, 5, 9 };
            for (int y = day.Year; y <= day.Year + 2 && list.Count < 3; y++)
            {
                for (int i = 0; i < targetMonths.Length && list.Count < 3; i++)
                {
                    DateTime first = new DateTime(y, targetMonths[i], 1);
                    if (first > day.Date)
                    {
                        list.Add(string.Format(CultureInfo.InvariantCulture, "{0}{1:00}{2:00}", sym, y % 100, targetMonths[i]));
                    }
                }
            }
            return list.ToArray();
        }

        public static string[] IronContracts(DateTime day)
        {
            return DceMainContracts("I", day);
        }

        public static DateTime PersonalHoldingDeadline(string code, out bool estimated)
        {
            lock (CalendarLock)
            {
                EnsureCacheLoadedLocked();
                string trimmed = (code ?? "").Trim();
                if (trimmed.Length < 5)
                    throw new ArgumentException("Invalid contract code: " + code, "code");
                int digitsStart = trimmed.Length - 4;
                int year = 2000 + int.Parse(trimmed.Substring(digitsStart, 2), CultureInfo.InvariantCulture);
                int month = int.Parse(trimmed.Substring(digitsStart + 2, 2), CultureInfo.InvariantCulture);
                DateTime deliveryMonth = new DateTime(year, month, 1);
                DateTime deadline = deliveryMonth.AddDays(-1);
                while (!IsTradingDayLocked(deadline))
                    deadline = deadline.AddDays(-1);
                DateTime monthEnd = deliveryMonth.AddDays(-1);
                estimated = (!CoveredYears.Contains(deadline.Year)) || (!CoveredYears.Contains(monthEnd.Year));
                return deadline;
            }
        }
    }
}
