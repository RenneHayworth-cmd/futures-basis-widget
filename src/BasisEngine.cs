using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Xml.Linq;

namespace BasisWidget
{
    public static class QuoteHttp
    {
        private static readonly HttpClient ProxyClient = CreateClient(true);
        private static readonly HttpClient DirectClient = CreateClient(false);
        private static readonly Encoding Gb18030 = ResolveEncoding("GB18030");
        private static readonly Encoding Gbk = ResolveEncoding("GBK");

        private static Encoding ResolveEncoding(string name)
        {
            try { return Encoding.GetEncoding(name); }
            catch { return Encoding.UTF8; }
        }

        private static HttpClient CreateClient(bool useProxy)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            HttpClientHandler handler = new HttpClientHandler();
            handler.UseProxy = useProxy;
            handler.AllowAutoRedirect = true;
            HttpClient client = new HttpClient(handler);
            client.Timeout = TimeSpan.FromSeconds(5);
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://finance.sina.com.cn/");
            return client;
        }

        private static byte[] FetchOnce(HttpClient client, string url)
        {
            HttpResponseMessage resp = client.GetAsync(url).GetAwaiter().GetResult();
            resp.EnsureSuccessStatusCode();
            return resp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
        }

        public static byte[] GetBytes(string url, bool allowHttpFallback)
        {
            Exception lastErr = null;
            HttpClient[] clients = new HttpClient[] { ProxyClient, DirectClient };
            for (int i = 0; i < clients.Length; i++)
            {
                try { return FetchOnce(clients[i], url); }
                catch (Exception ex) { lastErr = ex; }
            }
            if (allowHttpFallback && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                string fallback = "http://" + url.Substring("https://".Length);
                for (int i = 0; i < clients.Length; i++)
                {
                    try { return FetchOnce(clients[i], fallback); }
                    catch (Exception ex) { lastErr = ex; }
                }
            }
            throw lastErr ?? new HttpRequestException("请求失败");
        }

        public static string GetGb18030(string url, bool allowHttpFallback)
        {
            return Gb18030.GetString(GetBytes(url, allowHttpFallback));
        }

        public static string GetGbk(string url, bool allowHttpFallback)
        {
            return Gbk.GetString(GetBytes(url, allowHttpFallback));
        }

        public static string GetUtf8(string url)
        {
            return Encoding.UTF8.GetString(GetBytes(url, false));
        }

        public static Dictionary<string, object> GetJsonObject(string url)
        {
            string text = GetUtf8(url);
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 8 * 1024 * 1024;
            return ser.DeserializeObject(text) as Dictionary<string, object>;
        }

        public static bool TryGetUtf8(string url, out string body, out int statusCode)
        {
            body = null;
            statusCode = 0;
            HttpClient[] clients = new HttpClient[] { ProxyClient, DirectClient };
            for (int i = 0; i < clients.Length; i++)
            {
                try
                {
                    using (HttpResponseMessage resp = clients[i].GetAsync(url).GetAwaiter().GetResult())
                    {
                        statusCode = (int)resp.StatusCode;
                        if (resp.IsSuccessStatusCode)
                        {
                            byte[] bytes = resp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                            body = Encoding.UTF8.GetString(bytes);
                            return true;
                        }
                        if (resp.StatusCode == HttpStatusCode.NotFound)
                        {
                            return false;
                        }
                    }
                }
                catch
                {
                }
            }
            return false;
        }
    }

    public static class HolidaySyncService
    {
        private static readonly object SyncLock = new object();

        // NateScarlet/holiday-cn（与国务院办公厅年度放假通知同步，提供国内免代理 CDN 与 GitHub 源站兜底）
        private static readonly string[] MirrorTemplates = new string[]
        {
            "https://fastly.jsdelivr.net/gh/NateScarlet/holiday-cn@master/{0}.json",
            "https://cdn.jsdelivr.net/gh/NateScarlet/holiday-cn@master/{0}.json",
            "https://gcore.jsdelivr.net/gh/NateScarlet/holiday-cn@master/{0}.json",
            "https://raw.githubusercontent.com/NateScarlet/holiday-cn/master/{0}.json"
        };

        public static bool SyncMissingYears(DateTime now, bool force)
        {
            return SyncMissingYears(now, force, DefaultFetch);
        }

        private static Tuple<bool, string, int> DefaultFetch(string url)
        {
            string body;
            int code;
            bool ok = QuoteHttp.TryGetUtf8(url, out body, out code);
            return Tuple.Create(ok, body, code);
        }

        public static bool SyncMissingYears(DateTime now, bool force, Func<string, Tuple<bool, string, int>> fetcher)
        {
            lock (SyncLock)
            {
                List<int> pending = MarketCalendar.GetYearsNeedingFetch(now, force);
                if (pending.Count == 0) return false;

                bool anyUpdated = false;
                for (int i = 0; i < pending.Count; i++)
                {
                    int year = pending[i];
                    bool loaded = false;

                    for (int m = 0; m < MirrorTemplates.Length; m++)
                    {
                        string url = string.Format(CultureInfo.InvariantCulture, MirrorTemplates[m], year);
                        Tuple<bool, string, int> res = null;
                        try { res = fetcher(url); }
                        catch { res = null; }
                        if (res == null) continue;

                        if (res.Item1 && !string.IsNullOrEmpty(res.Item2))
                        {
                            List<DateTime> dates = MarketCalendar.ParseHolidayCnJson(res.Item2, year);
                            if (dates != null)
                            {
                                if (MarketCalendar.MergeYearHolidays(year, dates, now))
                                    anyUpdated = true;
                                loaded = true;
                                break;
                            }
                        }
                    }

                    // 无论 404 还是网络异常，均记录本次尝试时间（当年缺失按天重试，11月起下一年按周检查）
                    if (!loaded)
                    {
                        MarketCalendar.MarkYearChecked(year, now);
                    }
                }
                return anyUpdated;
            }
        }
    }

    internal sealed class SavedQuote
    {
        public double Price;
        public double? Previous;
        public double? Change;
        public double? ChangePct;
        public string TimeIso;
        public string Source;
        public string Kind;
        public bool ConfirmedClose;
        public string SessionIso;
        public string TradeDate;
        public bool DayClose;
        public SavedQuote Spot; // for index contract rows
        public int ChangeBasisVersion;

        public DateTime ParsedTime()
        {
            DateTime dt;
            if (DateTime.TryParseExact(TimeIso, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                return dt;
            if (DateTime.TryParse(TimeIso, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                return dt;
            return DateTime.MinValue;
        }

        public static SavedQuote FromQuote(Quote q, string kind, bool confirmedClose)
        {
            SavedQuote s = new SavedQuote();
            s.Price = Math.Round(q.Price, 2, MidpointRounding.AwayFromZero);
            s.Previous = (q.Previous.HasValue && !double.IsNaN(q.Previous.Value) && !double.IsInfinity(q.Previous.Value) && q.Previous.Value > 0)
                ? (double?)Math.Round(q.Previous.Value, 4, MidpointRounding.AwayFromZero)
                : null;
            s.Change = q.Change.HasValue ? (double?)Math.Round(q.Change.Value, 2, MidpointRounding.AwayFromZero) : null;
            s.ChangePct = q.ChangePct.HasValue ? (double?)Math.Round(q.ChangePct.Value, 2, MidpointRounding.AwayFromZero) : null;
            s.TimeIso = Formatting.FormatTimestamp(q.Stamp);
            s.Source = q.Source;
            s.Kind = kind;
            s.ConfirmedClose = confirmedClose;
            return s;
        }
    }

    internal sealed class IndexCacheState
    {
        public string ListingDay;
        public Dictionary<string, string> Contracts = new Dictionary<string, string>();
        public Dictionary<string, SavedQuote> Spots = new Dictionary<string, SavedQuote>();
        public Dictionary<string, SavedQuote> Rows = new Dictionary<string, SavedQuote>();
    }

    internal sealed class DcePairCache
    {
        public SavedQuote Near;
        public SavedQuote Far;
        public string SessionIso;
        public string TradeDate;
        public bool DayClose;
    }

    internal sealed class DceCacheState
    {
        public List<string> Listed = new List<string>();
        public string ListingDay;
        public string BaseCode;
        public SavedQuote BaseQuote;
        public Dictionary<string, DcePairCache> Rows = new Dictionary<string, DcePairCache>();
    }

    public sealed class IndexBasisEngine
    {
        internal const int PrevSettleChangeBasisVersion = 2;

        private static readonly Regex ContractRegex = new Regex(@"^(IH|IF|IC|IM)\d{2}(0[1-9]|1[012])$", RegexOptions.Compiled);
        private static readonly Regex TencentRegex = new Regex(@"v_(\w+)=""([^""]*)""", RegexOptions.Compiled);
        private static readonly Regex SinaRegex = new Regex(@"hq_str_(\w+)=""([^""]*)""", RegexOptions.Compiled);

        private static readonly Dictionary<string, string> ProductSpotSymbols = new Dictionary<string, string>
        {
            { "IH", "sh000016" },
            { "IF", "sh000300" },
            { "IC", "sh000905" },
            { "IM", "sh000852" }
        };

        private static readonly Dictionary<string, string> ProductDisplayNames = new Dictionary<string, string>
        {
            { "IH", "上证50" },
            { "IF", "沪深300" },
            { "IC", "中证500" },
            { "IM", "中证1000" }
        };

        private static readonly TimeSpan OpenTime = new TimeSpan(9, 30, 0);
        private static readonly TimeSpan LunchTime = new TimeSpan(11, 30, 0);
        private static readonly TimeSpan LunchConfirmTime = new TimeSpan(11, 30, 18);
        private static readonly TimeSpan ResumeTime = new TimeSpan(13, 0, 0);
        private static readonly TimeSpan CloseTime = new TimeSpan(15, 0, 0);
        private static readonly TimeSpan CloseConfirmTime = new TimeSpan(15, 2, 0);

        private readonly object _lock = new object();
        private readonly string _cachePath;
        private IndexCacheState _state;
        private string _lastKey = "";
        private int _lunchAttempts = 0;
        private long _lastFetchTick = -999999;
        private BasisSnapshotView _lastView;
        private int _viewVersion = 0;
        private int _appliedViewVersion = 0;

        public IndexBasisEngine(string cachePath)
        {
            _cachePath = cachePath;
        }

        public void InvalidateView()
        {
            Interlocked.Increment(ref _viewVersion);
        }

        internal void EnsureLoaded()
        {
            if (_state != null) return;
            try
            {
                if (File.Exists(_cachePath))
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    _state = ser.Deserialize<IndexCacheState>(File.ReadAllText(_cachePath, Encoding.UTF8));
                }
            }
            catch
            {
                _state = null;
            }
            if (_state == null) _state = new IndexCacheState();
            if (_state.Contracts == null) _state.Contracts = new Dictionary<string, string>();
            if (_state.Spots == null) _state.Spots = new Dictionary<string, SavedQuote>();
            if (_state.Rows == null) _state.Rows = new Dictionary<string, SavedQuote>();
            foreach (KeyValuePair<string, SavedQuote> kv in _state.Rows)
            {
                SavedQuote row = kv.Value;
                if (row != null && row.ChangeBasisVersion < PrevSettleChangeBasisVersion)
                {
                    row.Change = null;
                    row.ChangePct = null;
                }
            }
        }

        private void SaveState()
        {
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                string json = ser.Serialize(_state);
                string tmp = _cachePath + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(_cachePath)) File.Delete(_cachePath);
                File.Move(tmp, _cachePath);
            }
            catch
            {
            }
        }

        private static void ComputeSession(DateTime now, out string mode, out DateTime targetDay, out double waitSec)
        {
            DateTime day = now.Date;
            TimeSpan clock = now.TimeOfDay;
            if (MarketCalendar.IsTradingDay(day))
            {
                if (clock < OpenTime)
                {
                    mode = "收盘";
                    targetDay = MarketCalendar.AdjacentTradingDay(day, -1);
                    waitSec = (day.Add(OpenTime) - now).TotalSeconds;
                    return;
                }
                if (clock < LunchTime)
                {
                    mode = "盘中";
                    targetDay = day;
                    waitSec = Math.Min(5.0, (day.Add(LunchTime) - now).TotalSeconds);
                    return;
                }
                if (clock < ResumeTime)
                {
                    mode = "午休";
                    targetDay = day;
                    waitSec = (day.Add(ResumeTime) - now).TotalSeconds;
                    return;
                }
                if (clock < CloseTime)
                {
                    mode = "盘中";
                    targetDay = day;
                    waitSec = Math.Min(5.0, (day.Add(CloseTime) - now).TotalSeconds);
                    return;
                }
                targetDay = day;
            }
            else
            {
                targetDay = MarketCalendar.AdjacentTradingDay(day, -1);
            }
            DateTime nextOpen = MarketCalendar.AdjacentTradingDay(day, 1).Add(OpenTime);
            mode = "收盘";
            waitSec = (nextOpen - now).TotalSeconds;
        }

        private static Dictionary<string, Tuple<string, bool>> ExpectedContracts(DateTime day)
        {
            List<Tuple<string, string, bool>> months = new List<Tuple<string, string, bool>>();
            int n = day.Year * 12 + day.Month - 1;
            while (months.Count < 4)
            {
                int year = n / 12;
                int month = n % 12 + 1;
                bool est;
                DateTime expiry = MarketCalendar.IndexDeliveryDate(year, month, out est);
                if (expiry >= day.Date && (months.Count < 2 || month % 3 == 0))
                {
                    string ym = string.Format(CultureInfo.InvariantCulture, "{0:00}{1:00}", year % 100, month);
                    months.Add(Tuple.Create(ym, expiry.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), est));
                }
                n++;
            }
            Dictionary<string, Tuple<string, bool>> map = new Dictionary<string, Tuple<string, bool>>();
            string[] prods = BasisCatalog.IndexSymbols;
            for (int p = 0; p < prods.Length; p++)
            {
                for (int i = 0; i < months.Count; i++)
                {
                    map[prods[p] + months[i].Item1] = Tuple.Create(months[i].Item2, months[i].Item3);
                }
            }
            return map;
        }

        private static bool IsCompleteListing(Dictionary<string, string> listed)
        {
            if (listed == null || listed.Count != 16) return false;
            int ih = 0, iff = 0, ic = 0, im = 0;
            foreach (string c in listed.Keys)
            {
                if (c.StartsWith("IH")) ih++;
                else if (c.StartsWith("IF")) iff++;
                else if (c.StartsWith("IC")) ic++;
                else if (c.StartsWith("IM")) im++;
            }
            return ih == 4 && iff == 4 && ic == 4 && im == 4;
        }

        private Dictionary<string, Tuple<string, bool>> ResolveContracts(DateTime day)
        {
            string dayStr = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (_state.ListingDay == dayStr && IsCompleteListing(_state.Contracts))
            {
                Dictionary<string, Tuple<string, bool>> cached = new Dictionary<string, Tuple<string, bool>>();
                foreach (KeyValuePair<string, string> kv in _state.Contracts)
                    cached[kv.Key] = Tuple.Create(kv.Value, false);
                return cached;
            }

            Dictionary<string, string> listed = FetchCffexContracts(day);
            if (IsCompleteListing(listed))
            {
                _state.ListingDay = dayStr;
                _state.Contracts = listed;
                Dictionary<string, Tuple<string, bool>> res = new Dictionary<string, Tuple<string, bool>>();
                foreach (KeyValuePair<string, string> kv in listed)
                    res[kv.Key] = Tuple.Create(kv.Value, false);
                return res;
            }
            return ExpectedContracts(day);
        }

        private static Dictionary<string, string> FetchCffexContracts(DateTime day)
        {
            Dictionary<string, string> result = new Dictionary<string, string>();
            try
            {
                string url = string.Format(CultureInfo.InvariantCulture,
                    "http://www.cffex.com.cn/sj/jycs/{0:yyyyMM}/{0:dd}/index.xml", day);
                byte[] bytes = QuoteHttp.GetBytes(url, false);
                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    XDocument doc = XDocument.Load(ms);
                    string dayCompact = day.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                    foreach (XElement row in doc.Descendants("INDEX"))
                    {
                        XElement idEl = row.Element("INSTRUMENT_ID");
                        XElement tdEl = row.Element("TRADING_DAY");
                        XElement edEl = row.Element("END_TRADING_DAY");
                        if (idEl == null || tdEl == null || edEl == null) continue;
                        string code = idEl.Value.Trim();
                        if (!ContractRegex.IsMatch(code)) continue;
                        if (tdEl.Value.Trim() != dayCompact) continue;
                        DateTime expiry;
                        if (!DateTime.TryParseExact(edEl.Value.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out expiry))
                            continue;
                        if (expiry >= day.Date)
                            result[code] = expiry.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    }
                }
            }
            catch
            {
            }
            return result;
        }

        private static Dictionary<string, Quote> FetchTencent(string[] symbols)
        {
            Dictionary<string, Quote> result = new Dictionary<string, Quote>();
            try
            {
                string text = QuoteHttp.GetGbk("https://qt.gtimg.cn/q=" + string.Join(",", symbols), true);
                HashSet<string> wanted = new HashSet<string>(symbols);
                foreach (Match m in TencentRegex.Matches(text))
                {
                    string sym = m.Groups[1].Value;
                    if (!wanted.Contains(sym)) continue;
                    string[] f = m.Groups[2].Value.Split('~');
                    if (f.Length <= 30 || f[2] != sym.Substring(2)) continue;
                    DateTime stamp;
                    if (!DateTime.TryParseExact(f[30], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp))
                        continue;
                    Quote q = Quote.Create(Formatting.ParsePositive(f[3]), Formatting.ParsePositive(f[4]), stamp, "腾讯");
                    if (q != null) result[sym] = q;
                }
            }
            catch
            {
            }
            return result;
        }

        internal static Dictionary<string, Quote> FetchSina(IEnumerable<string> symbols)
        {
            Dictionary<string, Quote> result = new Dictionary<string, Quote>();
            try
            {
                List<string> names = new List<string>();
                foreach (string s in symbols)
                    names.Add(ContractRegex.IsMatch(s) ? ("nf_" + s) : s);
                if (names.Count == 0) return result;
                HashSet<string> wanted = new HashSet<string>(names);
                string text = QuoteHttp.GetGb18030("https://hq.sinajs.cn/list=" + string.Join(",", names), true);
                foreach (Match m in SinaRegex.Matches(text))
                {
                    string name = m.Groups[1].Value;
                    if (!wanted.Contains(name)) continue;
                    string[] f = m.Groups[2].Value.Split(',');
                    bool future = name.StartsWith("nf_");
                    int dayIdx = future ? 36 : 30;
                    int timeIdx = future ? 37 : 31;
                    int prevIdx = future ? 14 : 2;
                    if (f.Length <= Math.Max(dayIdx, timeIdx)) continue;
                    DateTime stamp;
                    if (!DateTime.TryParseExact(f[dayIdx] + " " + f[timeIdx], "yyyy-MM-dd HH:mm:ss",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp))
                        continue;
                    string key = future ? name.Substring(3) : name;
                    Quote q = Quote.Create(Formatting.ParsePositive(f[3]), Formatting.ParsePositive(f[prevIdx]), stamp, "新浪");
                    if (q != null) result[key] = q;
                }
            }
            catch
            {
            }
            return result;
        }

        internal static Dictionary<string, Quote> FetchEastMoneyCffex(IEnumerable<string> codes)
        {
            Dictionary<string, Quote> result = new Dictionary<string, Quote>();
            try
            {
                HashSet<string> wanted = new HashSet<string>(codes);
                Dictionary<string, object> data = QuoteHttp.GetJsonObject(
                    "https://futsseapi.eastmoney.com/list/CFFEX?orderBy=dm&sort=asc&pageSize=120&pageIndex=0");
                if (data == null || !data.ContainsKey("list")) return result;
                object[] rows = data["list"] as object[];
                if (rows == null) return result;
                for (int i = 0; i < rows.Length; i++)
                {
                    Dictionary<string, object> row = rows[i] as Dictionary<string, object>;
                    if (row == null) continue;
                    string code = row.ContainsKey("dm") && row["dm"] != null ? row["dm"].ToString() : "";
                    string uid = row.ContainsKey("uid") && row["uid"] != null ? row["uid"].ToString() : "";
                    if (!wanted.Contains(code) || uid != ("CFFEX|" + code)) continue;
                    long utime;
                    if (!row.ContainsKey("utime") || !long.TryParse(Convert.ToString(row["utime"], CultureInfo.InvariantCulture), out utime))
                        continue;
                    DateTime stamp = MarketCalendar.FromUnixSeconds(utime);
                    double? p = row.ContainsKey("p") ? Formatting.ParsePositive(Convert.ToString(row["p"], CultureInfo.InvariantCulture)) : null;
                    double? prev = row.ContainsKey("zjsj") ? Formatting.ParsePositive(Convert.ToString(row["zjsj"], CultureInfo.InvariantCulture)) : null;
                    Quote q = Quote.Create(p, prev, stamp, "东方财富");
                    if (q != null) result[code] = q;
                }
            }
            catch
            {
            }
            return result;
        }

        private static Quote FetchLunchIndex(string symbol, DateTime day)
        {
            try
            {
                Dictionary<string, object> root = QuoteHttp.GetJsonObject(
                    "https://web.ifzq.gtimg.cn/appstock/app/minute/query?code=" + symbol);
                Dictionary<string, object> data = root["data"] as Dictionary<string, object>;
                Dictionary<string, object> payload = data[symbol] as Dictionary<string, object>;
                Dictionary<string, object> series = payload["data"] as Dictionary<string, object>;
                string dayCompact = day.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                if (Convert.ToString(series["date"], CultureInfo.InvariantCulture) != dayCompact) return null;

                double? prev = null;
                if (payload.ContainsKey("qt"))
                {
                    Dictionary<string, object> qt = payload["qt"] as Dictionary<string, object>;
                    if (qt != null && qt.ContainsKey(symbol))
                    {
                        object[] snap = qt[symbol] as object[];
                        if (snap != null && snap.Length > 30 && Convert.ToString(snap[2]) == symbol.Substring(2)
                            && Convert.ToString(snap[30]).StartsWith(dayCompact))
                        {
                            prev = Formatting.ParsePositive(Convert.ToString(snap[4], CultureInfo.InvariantCulture));
                        }
                    }
                }
                object[] records = series["data"] as object[];
                if (records == null) return null;
                for (int i = records.Length - 1; i >= 0; i--)
                {
                    string[] parts = Convert.ToString(records[i]).Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2 && parts[0] == "1130")
                    {
                        return Quote.Create(Formatting.ParsePositive(parts[1]), prev, day.Date.Add(LunchTime), "腾讯午盘分时");
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private static Quote FetchIndexClose(string symbol, DateTime day, DateTime previousDay, DateTime now)
        {
            try
            {
                string dayStr = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                string prevStr = previousDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                string url = string.Format(CultureInfo.InvariantCulture,
                    "https://web.ifzq.gtimg.cn/appstock/app/fqkline/get?param={0},day,{1},{2},4,qfq",
                    symbol, prevStr, dayStr);
                Dictionary<string, object> root = QuoteHttp.GetJsonObject(url);
                Dictionary<string, object> data = root["data"] as Dictionary<string, object>;
                Dictionary<string, object> series = data[symbol] as Dictionary<string, object>;
                object[] barArr = (series.ContainsKey("day") ? series["day"] : series["qfqday"]) as object[];
                Dictionary<string, double?> prices = new Dictionary<string, double?>();
                if (barArr != null)
                {
                    for (int i = 0; i < barArr.Length; i++)
                    {
                        object[] r = barArr[i] as object[];
                        if (r != null && r.Length >= 3)
                            prices[Convert.ToString(r[0])] = Formatting.ParsePositive(Convert.ToString(r[2], CultureInfo.InvariantCulture));
                    }
                }

                double? close = prices.ContainsKey(dayStr) ? prices[dayStr] : null;
                double? prevClose = prices.ContainsKey(prevStr) ? prices[prevStr] : null;
                if (day.Date == now.Date)
                {
                    if (now.TimeOfDay < CloseConfirmTime) return null;
                    Dictionary<string, object> qt = series.ContainsKey("qt") ? series["qt"] as Dictionary<string, object> : null;
                    object[] tick = (qt != null && qt.ContainsKey(symbol)) ? qt[symbol] as object[] : null;
                    if (tick == null || tick.Length <= 30 || Convert.ToString(tick[2]) != symbol.Substring(2)) return null;
                    DateTime stamp;
                    if (!DateTime.TryParseExact(Convert.ToString(tick[30]), "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp))
                        return null;
                    double? latest = Formatting.ParsePositive(Convert.ToString(tick[3], CultureInfo.InvariantCulture));
                    if (stamp.Date != day.Date || stamp.TimeOfDay < CloseTime || !close.HasValue || !latest.HasValue
                        || Math.Abs(close.Value - latest.Value) > 0.011)
                        return null;
                }
                return Quote.Create(close, prevClose, day.Date.Add(CloseTime), "腾讯日线");
            }
            catch
            {
                return null;
            }
        }

        internal static Dictionary<string, Tuple<double?, double?>> FetchCffexCloses(DateTime day)
        {
            Dictionary<string, Tuple<double?, double?>> result = new Dictionary<string, Tuple<double?, double?>>();
            try
            {
                string url = string.Format(CultureInfo.InvariantCulture,
                    "http://www.cffex.com.cn/sj/hqsj/rtj/{0:yyyyMM}/{0:dd}/{0:yyyyMMdd}_1.csv", day);
                string text = QuoteHttp.GetGb18030(url, false);
                string[] lines = text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length < 2) return result;
                string[] headers = lines[0].Split(',');
                int codeIdx = -1, closeIdx = -1, prevSettleIdx = -1;
                for (int i = 0; i < headers.Length; i++)
                {
                    string h = headers[i].Trim().Trim('\uFEFF', '"');
                    if (h == "合约代码") codeIdx = i;
                    else if (h == "今收盘") closeIdx = i;
                    else if (h == "前结算") prevSettleIdx = i;
                }
                if (codeIdx < 0 || closeIdx < 0) return result;
                int maxReqIdx = Math.Max(codeIdx, closeIdx);
                for (int i = 1; i < lines.Length; i++)
                {
                    string[] cols = lines[i].Split(',');
                    if (cols.Length <= maxReqIdx) continue;
                    string code = cols[codeIdx].Trim().Trim('"');
                    if (!ContractRegex.IsMatch(code)) continue;
                    double? close = Formatting.ParsePositive(cols[closeIdx].Trim().Trim('"'));
                    double? prevSettle = (prevSettleIdx >= 0 && cols.Length > prevSettleIdx)
                        ? Formatting.ParsePositive(cols[prevSettleIdx].Trim().Trim('"'))
                        : null;
                    result[code] = Tuple.Create(close, prevSettle);
                }
            }
            catch
            {
            }
            return result;
        }

        private static bool IsFresh(Quote q, DateTime now, string mode, bool future)
        {
            if (q == null || q.Stamp.Date != now.Date) return false;
            DateTime anchor = now;
            if (mode == "午休")
            {
                anchor = now.Date.Add(LunchTime);
                if (!future && q.Stamp.TimeOfDay < LunchTime) return false;
            }
            TimeSpan start = anchor.TimeOfDay >= ResumeTime ? ResumeTime : OpenTime;
            double age = (anchor - q.Stamp).TotalSeconds;
            double late = (future && mode == "午休") ? 59.0 : 5.0;
            return q.Stamp.TimeOfDay >= start && age >= -late && age <= 180.0 && q.Stamp <= now.AddSeconds(5);
        }

        private static bool IsConfirmed(SavedQuote q, string mode, DateTime day)
        {
            if (q == null || string.IsNullOrEmpty(q.TimeIso)) return false;
            string dayStr = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (q.Kind != mode || !q.TimeIso.StartsWith(dayStr)) return false;
            if (mode == "收盘") return q.ConfirmedClose;
            if (mode == "午休")
            {
                // 午休现货必须 >= 11:30:00；期货行的配对现货也必须 >= 11:30:00
                if (q.Spot != null)
                    return q.Spot.ParsedTime().TimeOfDay >= LunchTime;
                return q.ParsedTime().TimeOfDay >= LunchTime;
            }
            return true;
        }

        internal static bool IsConfirmedRow(SavedQuote q, string mode, DateTime day)
        {
            return q != null
                && q.ChangeBasisVersion >= PrevSettleChangeBasisVersion
                && q.Change.HasValue
                && q.ChangePct.HasValue
                && IsConfirmed(q, mode, day);
        }

        internal static bool Remember(Dictionary<string, SavedQuote> store, string key, SavedQuote value)
        {
            if (value == null) return false;
            SavedQuote old;
            if (store.TryGetValue(key, out old) && old != null)
            {
                string oldIso = old.TimeIso ?? "";
                string valIso = value.TimeIso ?? "";
                string oldDay = oldIso.Length >= 10 ? oldIso.Substring(0, 10) : "";
                string valDay = valIso.Length >= 10 ? valIso.Substring(0, 10) : "";
                if (oldDay.Length == 10 && valDay.Length == 10 && string.CompareOrdinal(valDay, oldDay) < 0)
                    return false;

                bool sameDay = (oldDay.Length == 10 && valDay == oldDay);
                if (sameDay && old.Kind == "收盘" && value.Kind != "收盘")
                    return false;
                if (sameDay && old.Kind == "收盘" && old.ConfirmedClose
                    && old.ChangeBasisVersion >= PrevSettleChangeBasisVersion
                    && value.ChangeBasisVersion < old.ChangeBasisVersion)
                    return false;

                if (!(sameDay && value.Kind == "收盘"))
                {
                    bool upgradingBasis = value.ChangeBasisVersion > old.ChangeBasisVersion;
                    if (value.Spot != null && old.Spot != null
                        && string.CompareOrdinal(value.Spot.TimeIso ?? "", old.Spot.TimeIso ?? "") < 0)
                        return false;

                    if (string.CompareOrdinal(valIso, oldIso) < 0)
                    {
                        DateTime oldDt = old.ParsedTime();
                        DateTime valDt = value.ParsedTime();
                        double deltaSec = (oldDt - valDt).TotalSeconds;
                        bool allowLunchUpgrade = upgradingBasis
                            && sameDay
                            && old.Kind == "午休"
                            && value.Kind == "午休"
                            && oldDt != DateTime.MinValue
                            && valDt != DateTime.MinValue
                            && valDt.TimeOfDay >= new TimeSpan(11, 29, 0)
                            && deltaSec >= 0.0
                            && deltaSec <= 60.0;
                        if (!allowLunchUpgrade)
                            return false;

                        double? prevSettle = null;
                        if (value.Previous.HasValue && !double.IsNaN(value.Previous.Value)
                            && !double.IsInfinity(value.Previous.Value) && value.Previous.Value > 0)
                        {
                            prevSettle = value.Previous.Value;
                        }
                        else if (value.Change.HasValue && !double.IsNaN(value.Change.Value)
                            && !double.IsInfinity(value.Change.Value))
                        {
                            double derived = value.Price - value.Change.Value;
                            if (!double.IsNaN(derived) && !double.IsInfinity(derived) && derived > 0)
                                prevSettle = Math.Round(derived, 4, MidpointRounding.AwayFromZero);
                        }
                        if (!prevSettle.HasValue)
                            return false;

                        double chg = old.Price - prevSettle.Value;
                        double pct = chg / prevSettle.Value * 100.0;
                        SavedQuote upgraded = new SavedQuote();
                        upgraded.Price = old.Price;
                        upgraded.Previous = Math.Round(prevSettle.Value, 4, MidpointRounding.AwayFromZero);
                        upgraded.Change = Math.Round(chg, 2, MidpointRounding.AwayFromZero);
                        upgraded.ChangePct = Math.Round(pct, 2, MidpointRounding.AwayFromZero);
                        upgraded.TimeIso = old.TimeIso;
                        upgraded.Source = old.Source;
                        upgraded.Kind = old.Kind;
                        upgraded.ConfirmedClose = old.ConfirmedClose;
                        upgraded.SessionIso = old.SessionIso;
                        upgraded.TradeDate = old.TradeDate;
                        upgraded.DayClose = old.DayClose;
                        upgraded.Spot = old.Spot;
                        upgraded.ChangeBasisVersion = value.ChangeBasisVersion;
                        store[key] = upgraded;
                        return true;
                    }
                }
            }
            store[key] = value;
            return true;
        }

        private static List<string> NormalizeActiveProducts(IList<string> activeProducts)
        {
            List<string> result = new List<string>();
            if (activeProducts == null || activeProducts.Count == 0)
                return result;
            HashSet<string> picked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < activeProducts.Count; i++)
            {
                string s = activeProducts[i];
                if (!string.IsNullOrWhiteSpace(s))
                    picked.Add(s.Trim().ToUpperInvariant());
            }
            for (int i = 0; i < BasisCatalog.IndexSymbols.Length; i++)
            {
                if (picked.Contains(BasisCatalog.IndexSymbols[i]))
                    result.Add(BasisCatalog.IndexSymbols[i]);
            }
            return result;
        }

        public BasisSnapshotView Snapshot(bool manual)
        {
            return Snapshot(manual, BasisCatalog.IndexSymbols);
        }

        public BasisSnapshotView Snapshot(bool manual, IList<string> activeProducts)
        {
            lock (_lock)
            {
                int curVer = Thread.VolatileRead(ref _viewVersion);
                if (curVer != _appliedViewVersion)
                {
                    _appliedViewVersion = curVer;
                    _lastView = null;
                    _lastKey = "";
                    _lastFetchTick = -999999;
                }

                DateTime now = MarketCalendar.NowShanghai();
                string mode;
                DateTime day;
                double waitSec;
                ComputeSession(now, out mode, out day, out waitSec);

                List<string> products = NormalizeActiveProducts(activeProducts);
                if (products.Count == 0)
                {
                    _lastKey = "";
                    _lastView = null;
                    BasisSnapshotView empty = new BasisSnapshotView();
                    empty.TradeDate = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    empty.Mode = mode;
                    empty.IsLive = false;
                    empty.HasError = false;
                    empty.NextRefreshMs = 60000;
                    return empty;
                }

                EnsureLoaded();

                bool waitingClose = (mode == "收盘" && day.Date == now.Date && now.TimeOfDay < CloseConfirmTime);
                bool waitingLunch = (mode == "午休" && day.Date == now.Date && now.TimeOfDay < LunchConfirmTime);
                string activeSig = string.Join(",", products);
                string key = string.Format(CultureInfo.InvariantCulture, "{0}|{1:yyyy-MM-dd}|{2}|{3}|{4}|{5}",
                    mode, day, now.TimeOfDay >= ResumeTime, waitingClose, waitingLunch, activeSig);
                if (key != _lastKey) _lunchAttempts = 0;

                long nowTick = MonotonicClock.ElapsedMs;
                int minIntervalMs = (manual || mode == "盘中") ? 4500 : 115000;
                bool due = (nowTick - _lastFetchTick) >= minIntervalMs || _lastView == null;
                if (key != _lastKey || (due && (mode != "午休" || manual || _lunchAttempts < 3)))
                {
                    _lastFetchTick = nowTick;
                    _lastView = Build(now, mode, day, products);
                    _lastKey = key;
                    SaveState();
                }

                DateTime afterNow = MarketCalendar.NowShanghai();
                string endMode;
                DateTime endDay;
                double endWait;
                ComputeSession(afterNow, out endMode, out endDay, out endWait);
                if (endMode != mode || endDay != day) endWait = 0.5;
                else if (mode == "盘中") endWait = Math.Min(endWait, 5.0);
                else if (waitingLunch) endWait = Math.Max(0.5, (day.Date.Add(LunchConfirmTime) - afterNow).TotalSeconds);
                else if (mode == "午休" && _lunchAttempts < 3 && _lastView.HasError) endWait = Math.Min(endWait, 60.0);
                else if (waitingClose) endWait = Math.Max(0.5, (day.Date.Add(CloseConfirmTime) - afterNow).TotalSeconds);
                else if (mode == "收盘" && day.Date == afterNow.Date && _lastView.HasError) endWait = Math.Min(endWait, 120.0);

                _lastView.NextRefreshMs = Math.Max(500, (int)Math.Round(endWait * 1000.0));
                return _lastView;
            }
        }

        internal static Dictionary<string, Quote> ResolveCloseFutures(
            List<string> missingContracts,
            Dictionary<string, Quote> sinaQuotes,
            Func<Dictionary<string, Tuple<double?, double?>>> fetchCffex,
            DateTime closeStamp)
        {
            return ResolveCloseFutures(missingContracts, sinaQuotes, fetchCffex, closeStamp, null);
        }

        internal static Dictionary<string, Quote> ResolveCloseFutures(
            List<string> missingContracts,
            Dictionary<string, Quote> sinaQuotes,
            Func<Dictionary<string, Tuple<double?, double?>>> fetchCffex,
            DateTime closeStamp,
            Dictionary<string, SavedQuote> cachedRows)
        {
            Dictionary<string, Quote> futCloses = new Dictionary<string, Quote>();
            Dictionary<string, Quote> sinaPartialCloses = new Dictionary<string, Quote>();
            if (missingContracts == null || missingContracts.Count == 0)
                return futCloses;

            string closeIso = Formatting.FormatTimestamp(closeStamp);
            HashSet<string> missingSet = new HashSet<string>(missingContracts);
            if (sinaQuotes != null)
            {
                foreach (KeyValuePair<string, Quote> kv in sinaQuotes)
                {
                    if (!missingSet.Contains(kv.Key)) continue;
                    if (kv.Value != null && kv.Value.Stamp == closeStamp)
                    {
                        if (kv.Value.Previous.HasValue)
                        {
                            Quote q = Quote.Create(kv.Value.Price, kv.Value.Previous, closeStamp, "新浪收盘快照");
                            if (q != null) futCloses[kv.Key] = q;
                        }
                        else
                        {
                            Quote q = Quote.Create(kv.Value.Price, null, closeStamp, "新浪收盘快照");
                            if (q != null) sinaPartialCloses[kv.Key] = q;
                        }
                    }
                }
            }

            List<string> stillMissing = missingContracts.Where(delegate(string c) { return !futCloses.ContainsKey(c); }).ToList();
            if (stillMissing.Count > 0 && fetchCffex != null)
            {
                Dictionary<string, Tuple<double?, double?>> curCffex = fetchCffex();
                if (curCffex != null)
                {
                    for (int i = 0; i < stillMissing.Count; i++)
                    {
                        string c = stillMissing[i];
                        Tuple<double?, double?> row;
                        if (!curCffex.TryGetValue(c, out row) || row == null) continue;
                        Quote q = row.Item1.HasValue
                            ? Quote.Create(row.Item1, row.Item2, closeStamp, "中金所日行情")
                            : null;
                        if (q == null && !row.Item1.HasValue && row.Item2.HasValue)
                        {
                            SavedQuote cached;
                            if (sinaPartialCloses.ContainsKey(c))
                            {
                                q = Quote.Create(sinaPartialCloses[c].Price, row.Item2, closeStamp, "新浪收盘快照");
                            }
                            else if (cachedRows != null && cachedRows.TryGetValue(c, out cached)
                                && cached != null && cached.Kind == "收盘" && cached.TimeIso == closeIso && cached.Price > 0)
                            {
                                q = Quote.Create(
                                    cached.Price,
                                    row.Item2,
                                    closeStamp,
                                    string.IsNullOrEmpty(cached.Source) ? "新浪收盘快照" : cached.Source);
                            }
                        }
                        if (q != null) futCloses[c] = q;
                    }
                }
            }

            foreach (KeyValuePair<string, Quote> kv in sinaPartialCloses)
            {
                if (!futCloses.ContainsKey(kv.Key))
                    futCloses[kv.Key] = kv.Value;
            }
            return futCloses;
        }

        private BasisSnapshotView Build(DateTime now, string mode, DateTime day, List<string> products)
        {
            Dictionary<string, Tuple<string, bool>> allContracts = ResolveContracts(day);
            HashSet<string> activeSet = new HashSet<string>(products);
            Dictionary<string, Tuple<string, bool>> contracts = new Dictionary<string, Tuple<string, bool>>();
            foreach (KeyValuePair<string, Tuple<string, bool>> kv in allContracts)
            {
                if (kv.Key.Length >= 2 && activeSet.Contains(kv.Key.Substring(0, 2)))
                    contracts[kv.Key] = kv.Value;
            }

            List<string> missingContracts = new List<string>();
            foreach (string c in contracts.Keys)
            {
                SavedQuote existing;
                if (!_state.Rows.TryGetValue(c, out existing) || !IsConfirmedRow(existing, mode, day))
                    missingContracts.Add(c);
            }
            List<string> missingSpotProds = new List<string>();
            for (int i = 0; i < products.Count; i++)
            {
                SavedQuote existing;
                if (!_state.Spots.TryGetValue(products[i], out existing) || !IsConfirmed(existing, mode, day))
                    missingSpotProds.Add(products[i]);
            }

            Dictionary<string, Quote> freshSpots = new Dictionary<string, Quote>();
            Dictionary<string, Tuple<SavedQuote, Quote>> freshPairs = new Dictionary<string, Tuple<SavedQuote, Quote>>();

            if (mode == "收盘")
            {
                if ((missingContracts.Count > 0 || missingSpotProds.Count > 0)
                    && (day.Date < now.Date || now.TimeOfDay >= CloseConfirmTime))
                {
                    DateTime prevDay = MarketCalendar.AdjacentTradingDay(day, -1);
                    DateTime closeStamp = day.Date.Add(CloseTime);

                    List<Task> waitList = new List<Task>();
                    Task<Dictionary<string, Quote>> sinaTask = missingContracts.Count > 0
                        ? Task.Run(delegate { return FetchSina(missingContracts); })
                        : Task.FromResult(new Dictionary<string, Quote>());
                    waitList.Add(sinaTask);

                    Dictionary<string, Task<Quote>> spotTasks = new Dictionary<string, Task<Quote>>();
                    for (int i = 0; i < missingSpotProds.Count; i++)
                    {
                        string prod = missingSpotProds[i];
                        string sym = ProductSpotSymbols[prod];
                        Task<Quote> st = Task.Run(delegate { return FetchIndexClose(sym, day, prevDay, now); });
                        spotTasks[prod] = st;
                        waitList.Add(st);
                    }
                    Task.WaitAll(waitList.ToArray());

                    foreach (KeyValuePair<string, Task<Quote>> kv in spotTasks)
                    {
                        if (kv.Value.Result != null) freshSpots[kv.Key] = kv.Value.Result;
                    }

                    Dictionary<string, Quote> futCloses = ResolveCloseFutures(
                        missingContracts,
                        sinaTask.Result,
                        delegate { return FetchCffexCloses(day); },
                        closeStamp,
                        _state.Rows);

                    for (int i = 0; i < missingContracts.Count; i++)
                    {
                        string c = missingContracts[i];
                        if (!futCloses.ContainsKey(c)) continue;
                        string p = c.Substring(0, 2);
                        SavedQuote spotSaved = null;
                        if (freshSpots.ContainsKey(p))
                            spotSaved = SavedQuote.FromQuote(freshSpots[p], mode, true);
                        else if (_state.Spots.ContainsKey(p) && IsConfirmed(_state.Spots[p], mode, day))
                            spotSaved = _state.Spots[p];
                        if (spotSaved != null)
                            freshPairs[c] = Tuple.Create(spotSaved, futCloses[c]);
                    }
                }
            }
            else if (mode == "盘中" || ((missingContracts.Count > 0 || missingSpotProds.Count > 0)
                && (mode != "午休" || now.TimeOfDay >= LunchConfirmTime)))
            {
                if (mode == "午休") _lunchAttempts++;
                string[] spotSyms = new string[products.Count];
                for (int i = 0; i < products.Count; i++)
                    spotSyms[i] = ProductSpotSymbols[products[i]];
                List<string> sinaList = new List<string>(spotSyms);
                sinaList.AddRange(contracts.Keys);

                List<Task> waitList = new List<Task>();
                Task<Dictionary<string, Quote>> tcTask = Task.Run(delegate { return FetchTencent(spotSyms); });
                Task<Dictionary<string, Quote>> snTask = Task.Run(delegate { return FetchSina(sinaList); });
                waitList.Add(tcTask);
                waitList.Add(snTask);

                Dictionary<string, Task<Quote>> lunchTasks = new Dictionary<string, Task<Quote>>();
                if (mode == "午休")
                {
                    for (int i = 0; i < products.Count; i++)
                    {
                        string prod = products[i];
                        string sym = ProductSpotSymbols[prod];
                        Task<Quote> lt = Task.Run(delegate { return FetchLunchIndex(sym, now.Date); });
                        lunchTasks[prod] = lt;
                        waitList.Add(lt);
                    }
                }
                Task.WaitAll(waitList.ToArray());

                Dictionary<string, Quote> tc = tcTask.Result;
                Dictionary<string, Quote> sn = snTask.Result;
                DateTime checkNow = MarketCalendar.NowShanghai();

                Dictionary<string, List<Quote>> spotCandidates = new Dictionary<string, List<Quote>>();
                for (int i = 0; i < products.Count; i++)
                {
                    string p = products[i];
                    string sym = ProductSpotSymbols[p];
                    List<Quote> cands = new List<Quote>();
                    if (mode == "午休" && lunchTasks.ContainsKey(p))
                    {
                        Quote lq = lunchTasks[p].Result;
                        if (IsFresh(lq, checkNow, mode, false)) cands.Add(lq);
                    }
                    if (tc.ContainsKey(sym) && IsFresh(tc[sym], checkNow, mode, false)) cands.Add(tc[sym]);
                    if (sn.ContainsKey(sym) && IsFresh(sn[sym], checkNow, mode, false)) cands.Add(sn[sym]);
                    spotCandidates[p] = cands;
                    if (cands.Count > 0) freshSpots[p] = cands[0];
                }

                List<string> missingFut = new List<string>();
                foreach (string c in contracts.Keys)
                {
                    string p = c.Substring(0, 2);
                    Quote fq = sn.ContainsKey(c) ? sn[c] : null;
                    Quote matchedSpot = MatchSpot(spotCandidates[p], fq, checkNow, mode);
                    if (matchedSpot != null)
                        freshPairs[c] = Tuple.Create(SavedQuote.FromQuote(matchedSpot, mode, false), fq);
                    else if (spotCandidates[p].Count > 0)
                        missingFut.Add(c);
                }
                if (missingFut.Count > 0)
                {
                    Dictionary<string, Quote> em = FetchEastMoneyCffex(missingFut);
                    DateTime emCheckNow = MarketCalendar.NowShanghai();
                    for (int i = 0; i < missingFut.Count; i++)
                    {
                        string c = missingFut[i];
                        string p = c.Substring(0, 2);
                        Quote fq = em.ContainsKey(c) ? em[c] : null;
                        List<Quote> validSpots = spotCandidates[p].Where(delegate(Quote sq) { return IsFresh(sq, emCheckNow, mode, false); }).ToList();
                        Quote matchedSpot = MatchSpot(validSpots, fq, emCheckNow, mode);
                        if (matchedSpot != null)
                            freshPairs[c] = Tuple.Create(SavedQuote.FromQuote(matchedSpot, mode, false), fq);
                    }
                }
            }

            BasisSnapshotView view = new BasisSnapshotView();
            view.TradeDate = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            view.Mode = mode;
            view.IsLive = (mode == "盘中");

            for (int pIdx = 0; pIdx < products.Count; pIdx++)
            {
                string product = products[pIdx];
                bool spotAccepted = false;
                if (freshSpots.ContainsKey(product))
                    spotAccepted = Remember(_state.Spots, product, SavedQuote.FromQuote(freshSpots[product], mode, mode == "收盘"));

                SavedQuote spotSaved = _state.Spots.ContainsKey(product) ? _state.Spots[product] : null;
                TableGroup group = new TableGroup();
                group.Name = ProductDisplayNames[product];
                group.Code = product;
                ApplyHeaderDisplay(group, spotSaved, spotAccepted, mode, day);
                if (group.StatusWarn) view.HasError = true;

                List<string> sortedCodes = contracts.Keys.Where(delegate(string c) { return c.StartsWith(product); }).OrderBy(delegate(string c) { return c; }).ToList();
                for (int rIdx = 0; rIdx < sortedCodes.Count; rIdx++)
                {
                    string code = sortedCodes[rIdx];
                    Tuple<string, bool> term = contracts[code];
                    bool accepted = false;
                    if (freshPairs.ContainsKey(code))
                    {
                        Tuple<SavedQuote, Quote> pair = freshPairs[code];
                        bool hasPrevSettleChange = pair.Item2 != null && pair.Item2.Change.HasValue && pair.Item2.ChangePct.HasValue;
                        SavedQuote cand = SavedQuote.FromQuote(pair.Item2, mode, mode == "收盘" && hasPrevSettleChange);
                        cand.ChangeBasisVersion = (cand.Change.HasValue && cand.ChangePct.HasValue) ? PrevSettleChangeBasisVersion : 0;
                        cand.Spot = pair.Item1;
                        accepted = Remember(_state.Rows, code, cand);
                    }
                    SavedQuote rowSaved = _state.Rows.ContainsKey(code) ? _state.Rows[code] : null;
                    TableRowItem item = BuildIndexRow(code, rIdx == 0, term.Item1, term.Item2, rowSaved, accepted, mode, day);
                    if (item.ShowWarnDot) view.HasError = true;
                    group.Rows.Add(item);
                }
                view.Groups.Add(group);
            }
            return view;
        }

        private static Quote MatchSpot(List<Quote> spots, Quote future, DateTime now, string mode)
        {
            if (future == null || !IsFresh(future, now, mode, true)) return null;
            for (int i = 0; i < spots.Count; i++)
            {
                if (Math.Abs((spots[i].Stamp - future.Stamp).TotalSeconds) <= 60.0)
                    return spots[i];
            }
            return null;
        }

        private static void ApplyHeaderDisplay(TableGroup group, SavedQuote q, bool current, string mode, DateTime day)
        {
            if (q == null)
            {
                group.PriceText = "—";
                group.ChangePctText = "—";
                group.StatusOrTimeText = mode == "收盘" ? "待收盘" : "暂无报价";
                group.StatusWarn = true;
                group.ToolTipText = group.StatusOrTimeText;
                return;
            }
            bool valid = (mode == "收盘" || mode == "午休") && IsConfirmed(q, mode, day);
            bool stale = !(valid || current);
            bool pendingClose = (mode == "收盘" && !valid);

            group.PriceText = Formatting.FormatNumber(q.Price, 2, false, "");
            group.ChangePctText = Formatting.FormatNumber(q.ChangePct, 2, true, "%");
            group.ChangePctValue = q.ChangePct;

            if (stale && pendingClose) { group.StatusOrTimeText = "上次有效·待收盘"; group.StatusWarn = true; }
            else if (stale) { group.StatusOrTimeText = "上次有效"; group.StatusWarn = true; }
            else if (pendingClose) { group.StatusOrTimeText = "待收盘"; group.StatusWarn = true; }
            else { group.StatusOrTimeText = q.TimeIso.Length >= 19 ? q.TimeIso.Substring(11, 8) : q.TimeIso; group.StatusWarn = false; }

            group.ToolTipText = string.Format("涨跌额 {0}\n{1} · {2}",
                Formatting.FormatNumber(q.Change, 2, true, ""), q.Source, q.TimeIso);
        }

        internal static TableRowItem BuildIndexRow(string code, bool isNear, string expiryStr, bool estimated,
            SavedQuote q, bool current, string mode, DateTime day)
        {
            TableRowItem item = new TableRowItem();
            item.Code = code;
            item.HighlightCode = isNear;
            item.DaysToolTip = "交割日 " + expiryStr;
            item.AnnualToolTip = "年化贴水";

            if (q == null)
            {
                item.PriceText = "—";
                item.ChangePctText = "—";
                item.DaysText = "—";
                item.BasisText = "—";
                item.AnnualText = "—";
                item.ShowWarnDot = true;
                item.ToolTipText = mode == "收盘" ? "暂无有效报价 · 待收盘" : "暂无有效报价";
                return item;
            }

            bool valid = (mode == "收盘" || mode == "午休") && IsConfirmedRow(q, mode, day);
            bool stale = !(valid || current);
            bool pendingClose = (mode == "收盘" && !valid);
            double? displayChange = q.ChangeBasisVersion >= PrevSettleChangeBasisVersion ? q.Change : null;
            double? displayChangePct = q.ChangeBasisVersion >= PrevSettleChangeBasisVersion ? q.ChangePct : null;

            item.PriceText = Formatting.FormatNumber(q.Price, 1, false, "");
            item.ChangePctText = Formatting.FormatNumber(displayChangePct, 2, true, "%");
            item.ChangePctValue = displayChangePct;
            item.ShowWarnDot = stale || pendingClose;

            int? days = null;
            double? basis = null;
            double? annual = null;
            if (q.Spot != null && q.TimeIso.Length >= 10)
            {
                DateTime expiryDt = DateTime.ParseExact(expiryStr, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                DateTime quoteDt = DateTime.ParseExact(q.TimeIso.Substring(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                int d = (expiryDt - quoteDt).Days;
                days = d;
                double b = q.Spot.Price - q.Price;
                basis = b;
                if (d > 0 && q.Spot.Price > 0)
                    annual = b / q.Spot.Price * 36500.0 / d;
            }

            item.DaysText = days.HasValue ? (days.Value.ToString(CultureInfo.InvariantCulture) + (estimated ? " 预估" : "")) : "—";
            item.BasisText = Formatting.FormatNumber(basis, 2, true, "");
            item.AnnualText = Formatting.FormatNumber(annual, 2, true, "%");
            item.NearDelivery = days.HasValue && days.Value >= 1 && days.Value <= 3;

            List<string> tips = new List<string>();
            if (stale) tips.Add(pendingClose ? "上次有效 · 待收盘" : "上次有效");
            else if (pendingClose) tips.Add("待收盘");
            tips.Add("涨跌额 " + Formatting.FormatNumber(displayChange, 2, true, ""));
            tips.Add(q.Source + " · " + q.TimeIso);
            if (q.Spot != null)
                tips.Add(string.Format("配对现货 {0} · {1} · {2}", Formatting.FormatNumber(q.Spot.Price, 2, false, ""), q.Spot.Source, q.Spot.TimeIso));
            tips.Add("交割日 " + expiryStr);
            item.ToolTipText = string.Join("\n", tips);
            return item;
        }
    }

    public sealed class DceCommoditySpec
    {
        public readonly string Symbol;
        public readonly string DisplayName;
        public readonly string SinaNamePrefix;
        public readonly int ExpectedListedCount;
        public readonly int PriceDigits;
        public readonly int ChangeDigits;
        public readonly string CacheFileName;

        public static readonly DceCommoditySpec Iron = new DceCommoditySpec(
            "I", "铁矿石", "铁矿石", 12, 1, 2, "iron_basis_native.json");

        public static readonly DceCommoditySpec Meal = new DceCommoditySpec(
            "M", "豆粕", "豆粕", 8, 0, 0, "meal_basis_native.json");

        public DceCommoditySpec(string symbol, string displayName, string sinaNamePrefix,
            int expectedListedCount, int priceDigits, int changeDigits, string cacheFileName)
        {
            Symbol = symbol;
            DisplayName = displayName;
            SinaNamePrefix = sinaNamePrefix;
            ExpectedListedCount = expectedListedCount;
            PriceDigits = priceDigits;
            ChangeDigits = changeDigits;
            CacheFileName = cacheFileName;
        }
    }

    public sealed class DceSnapshotResult
    {
        public TableGroup Group;
        public string TradeDate;
        public string Mode;
        public int NextRefreshMs;
        public bool IsLive;
        public bool HasError;
    }

    public sealed class DceBasisEngine
    {
        private static readonly Tuple<TimeSpan, TimeSpan>[] DaySessions = new Tuple<TimeSpan, TimeSpan>[]
        {
            Tuple.Create(new TimeSpan(9, 0, 0), new TimeSpan(10, 15, 0)),
            Tuple.Create(new TimeSpan(10, 30, 0), new TimeSpan(11, 30, 0)),
            Tuple.Create(new TimeSpan(13, 30, 0), new TimeSpan(15, 0, 0))
        };
        private static readonly TimeSpan NightOpen = new TimeSpan(21, 0, 0);
        private static readonly TimeSpan NightClose = new TimeSpan(23, 0, 0);

        private sealed class DceSession
        {
            public string Mode;
            public DateTime TradeDay;
            public DateTime ContractDay;
            public DateTime? Start;
            public DateTime End;
        }

        private readonly object _lock = new object();
        private readonly DceCommoditySpec _spec;
        private readonly string _cachePath;
        private readonly Regex _sinaRegex;
        private readonly Regex _codeRegex;
        private DceCacheState _state;
        private long _lastFetchTick = -999999;
        private long _lastCloseRetryTick = -999999;
        private long _lastListCheckTick = -999999;
        private string _activeSessionKey = "";
        private string _finalizedRecessKey = "";
        private HashSet<string> _currentPairs = new HashSet<string>();
        private string _currentBase = null;
        private int _viewVersion = 0;
        private int _appliedViewVersion = 0;

        public DceBasisEngine(DceCommoditySpec spec, string cachePath)
        {
            if (spec == null) throw new ArgumentNullException("spec");
            _spec = spec;
            _cachePath = cachePath;
            string escapedSym = Regex.Escape(_spec.Symbol);
            _sinaRegex = new Regex(@"hq_str_nf_(" + escapedSym + @"\d{4})=""([^""]*)""", RegexOptions.Compiled);
            _codeRegex = new Regex(@"^" + escapedSym + @"\d{2}(0[1-9]|1[012])$", RegexOptions.Compiled);
        }

        public void InvalidateView()
        {
            Interlocked.Increment(ref _viewVersion);
        }

        private void EnsureLoaded()
        {
            if (_state != null) return;
            try
            {
                if (File.Exists(_cachePath))
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    _state = ser.Deserialize<DceCacheState>(File.ReadAllText(_cachePath, Encoding.UTF8));
                }
            }
            catch
            {
                _state = null;
            }
            if (_state == null) _state = new DceCacheState();
            if (_state.Listed == null) _state.Listed = new List<string>();
            if (_state.Rows == null) _state.Rows = new Dictionary<string, DcePairCache>();
        }

        private void SaveState()
        {
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                string json = ser.Serialize(_state);
                string tmp = _cachePath + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(_cachePath)) File.Delete(_cachePath);
                File.Move(tmp, _cachePath);
            }
            catch
            {
            }
        }

        private static DceSession ComputeSession(DateTime now)
        {
            DateTime day = now.Date;
            DateTime following = MarketCalendar.AdjacentTradingDay(day, 1);
            if (MarketCalendar.IsTradingDay(day))
            {
                string[] beforeModes = new string[] { "收盘", "盘中休市", "午间休市" };
                for (int i = 0; i < DaySessions.Length; i++)
                {
                    DateTime segStart = day.Add(DaySessions[i].Item1);
                    DateTime segEnd = day.Add(DaySessions[i].Item2);
                    if (now < segStart)
                    {
                        DateTime previous = MarketCalendar.AdjacentTradingDay(day, -1);
                        if (beforeModes[i] == "收盘" && MarketCalendar.NightEnabled(previous))
                            return new DceSession { Mode = "夜盘休市", TradeDay = day, ContractDay = day, Start = null, End = segStart };
                        return new DceSession
                        {
                            Mode = beforeModes[i],
                            TradeDay = beforeModes[i] == "收盘" ? previous : day,
                            ContractDay = day,
                            Start = null,
                            End = segStart
                        };
                    }
                    if (now < segEnd)
                        return new DceSession { Mode = "日盘", TradeDay = day, ContractDay = day, Start = segStart, End = segEnd };
                }
                if (MarketCalendar.NightEnabled(day))
                {
                    DateTime nOpen = day.Add(NightOpen);
                    DateTime nClose = day.Add(NightClose);
                    if (now < nOpen)
                        return new DceSession { Mode = "日盘收盘", TradeDay = day, ContractDay = following, Start = null, End = nOpen };
                    if (now < nClose)
                        return new DceSession { Mode = "夜盘", TradeDay = following, ContractDay = following, Start = nOpen, End = nClose };
                    return new DceSession { Mode = "夜盘休市", TradeDay = following, ContractDay = following, Start = null, End = following.Add(DaySessions[0].Item1) };
                }
                return new DceSession { Mode = "日盘收盘", TradeDay = day, ContractDay = following, Start = null, End = following.Add(DaySessions[0].Item1) };
            }
            DateTime prevDay = MarketCalendar.AdjacentTradingDay(day, -1);
            if (MarketCalendar.NightEnabled(prevDay))
                return new DceSession { Mode = "夜盘休市", TradeDay = following, ContractDay = following, Start = null, End = following.Add(DaySessions[0].Item1) };
            return new DceSession { Mode = "休市", TradeDay = prevDay, ContractDay = following, Start = null, End = following.Add(DaySessions[0].Item1) };
        }

        private static Tuple<DateTime, DateTime> LastSessionWindow(DceSession s)
        {
            if (s.Mode == "夜盘休市")
            {
                DateTime night = MarketCalendar.AdjacentTradingDay(s.TradeDay, -1);
                return Tuple.Create(night.Add(NightOpen), night.Add(NightClose));
            }
            int idx = 2;
            if (s.Mode == "盘中休市") idx = 0;
            else if (s.Mode == "午间休市") idx = 1;
            return Tuple.Create(s.TradeDay.Add(DaySessions[idx].Item1), s.TradeDay.Add(DaySessions[idx].Item2));
        }

        private Dictionary<string, Quote> FetchSina(IEnumerable<string> codes, DceSession sess)
        {
            Dictionary<string, Quote> result = new Dictionary<string, Quote>();
            try
            {
                List<string> codeList = codes.ToList();
                if (codeList.Count == 0) return result;
                HashSet<string> wanted = new HashSet<string>(codeList);
                string url = "https://hq.sinajs.cn/list=" + string.Join(",", codeList.Select(delegate(string c) { return "nf_" + c; }));
                string text = QuoteHttp.GetGb18030(url, true);
                foreach (Match m in _sinaRegex.Matches(text))
                {
                    string code = m.Groups[1].Value;
                    if (!wanted.Contains(code)) continue;
                    string[] f = m.Groups[2].Value.Split(',');
                    if (f.Length < 18 || f[0] != (_spec.SinaNamePrefix + code.Substring(_spec.Symbol.Length))) continue;
                    DateTime d;
                    DateTime t;
                    if (!DateTime.TryParseExact(f[17], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) continue;
                    if (!DateTime.TryParseExact(f[1].PadLeft(6, '0'), "HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) continue;
                    TimeSpan clock = t.TimeOfDay;
                    if (sess.Mode == "夜盘" && d.Date == sess.TradeDay.Date && clock >= NightOpen && clock <= NightClose && sess.Start.HasValue)
                        d = sess.Start.Value.Date;
                    Quote q = Quote.Create(Formatting.ParsePositive(f[8]), Formatting.ParsePositive(f[10]), d.Date.Add(clock), "新浪");
                    if (q != null) result[code] = q;
                }
            }
            catch
            {
            }
            return result;
        }

        private Tuple<Dictionary<string, Quote>, bool> FetchEastMoney()
        {
            Dictionary<string, Quote> listing = new Dictionary<string, Quote>();
            bool complete = false;
            try
            {
                Dictionary<string, object> data = QuoteHttp.GetJsonObject(
                    "https://futsseapi.eastmoney.com/list/DCE?orderBy=dm&sort=asc&pageSize=500&pageIndex=0");
                if (data == null || !data.ContainsKey("list")) return Tuple.Create(listing, false);
                object[] rows = data["list"] as object[];
                if (rows == null) return Tuple.Create(listing, false);
                for (int i = 0; i < rows.Length; i++)
                {
                    Dictionary<string, object> row = rows[i] as Dictionary<string, object>;
                    if (row == null) continue;
                    string code = row.ContainsKey("dm") && row["dm"] != null ? row["dm"].ToString().ToUpperInvariant() : "";
                    string uid = row.ContainsKey("uid") && row["uid"] != null ? row["uid"].ToString() : "";
                    if (!_codeRegex.IsMatch(code) || uid != ("DCE|" + code.ToLowerInvariant())) continue;
                    long utime;
                    DateTime t;
                    if (!row.ContainsKey("utime") || !long.TryParse(Convert.ToString(row["utime"], CultureInfo.InvariantCulture), out utime))
                    {
                        listing[code] = null; continue;
                    }
                    DateTime stamp = MarketCalendar.FromUnixSeconds(utime);
                    string jysj = row.ContainsKey("jysj") ? Convert.ToString(row["jysj"], CultureInfo.InvariantCulture).PadLeft(6, '0') : "";
                    if (!DateTime.TryParseExact(jysj, "HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t) || stamp.TimeOfDay != t.TimeOfDay)
                    {
                        listing[code] = null; continue;
                    }
                    double? p = row.ContainsKey("p") ? Formatting.ParsePositive(Convert.ToString(row["p"], CultureInfo.InvariantCulture)) : null;
                    double? prev = row.ContainsKey("zjsj") ? Formatting.ParsePositive(Convert.ToString(row["zjsj"], CultureInfo.InvariantCulture)) : null;
                    listing[code] = Quote.Create(p, prev, stamp, "东方财富");
                }
                int total = data.ContainsKey("total") ? Convert.ToInt32(data["total"], CultureInfo.InvariantCulture) : -1;
                complete = (total == rows.Length && listing.Count == _spec.ExpectedListedCount);
            }
            catch
            {
            }
            return Tuple.Create(listing, complete);
        }

        private Dictionary<string, Quote> FetchDayCloses(IEnumerable<string> codes, DateTime closeStamp)
        {
            Dictionary<string, Quote> result = new Dictionary<string, Quote>();
            List<string> codeList = codes.ToList();
            if (codeList.Count == 0) return result;
            // 新浪日盘收盘
            try
            {
                string url = "https://hq.sinajs.cn/list=" + string.Join(",", codeList.Select(delegate(string c) { return "nf_" + c; }));
                string text = QuoteHttp.GetGb18030(url, true);
                HashSet<string> wanted = new HashSet<string>(codeList);
                foreach (Match m in _sinaRegex.Matches(text))
                {
                    string code = m.Groups[1].Value;
                    if (!wanted.Contains(code)) continue;
                    string[] f = m.Groups[2].Value.Split(',');
                    if (f.Length < 18 || f[0] != (_spec.SinaNamePrefix + code.Substring(_spec.Symbol.Length))) continue;
                    DateTime d, t;
                    if (!DateTime.TryParseExact(f[17], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) continue;
                    if (!DateTime.TryParseExact(f[1].PadLeft(6, '0'), "HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) continue;
                    if (d.Date == closeStamp.Date && t.TimeOfDay >= closeStamp.TimeOfDay && t.TimeOfDay < NightOpen)
                    {
                        double? closeP = Formatting.ParsePositive(f[5]);
                        double? lastP = Formatting.ParsePositive(f[8]);
                        double? prev = Formatting.ParsePositive(f[10]);
                        if (closeP.HasValue && lastP.HasValue && Math.Abs(closeP.Value - lastP.Value) < 1e-6)
                            result[code] = Quote.Create(closeP, prev, closeStamp, "新浪日盘收盘");
                    }
                }
            }
            catch
            {
            }

            List<string> missing = codeList.Where(delegate(string c) { return !result.ContainsKey(c); }).ToList();
            if (missing.Count > 0)
            {
                try
                {
                    HashSet<string> wanted = new HashSet<string>(missing);
                    Dictionary<string, object> data = QuoteHttp.GetJsonObject(
                        "https://futsseapi.eastmoney.com/list/DCE?orderBy=dm&sort=asc&pageSize=500&pageIndex=0");
                    object[] rows = (data != null && data.ContainsKey("list")) ? data["list"] as object[] : null;
                    if (rows != null)
                    {
                        for (int i = 0; i < rows.Length; i++)
                        {
                            Dictionary<string, object> row = rows[i] as Dictionary<string, object>;
                            if (row == null) continue;
                            string code = row.ContainsKey("dm") && row["dm"] != null ? row["dm"].ToString().ToUpperInvariant() : "";
                            string uid = row.ContainsKey("uid") && row["uid"] != null ? row["uid"].ToString() : "";
                            if (!wanted.Contains(code) || uid != ("DCE|" + code.ToLowerInvariant())) continue;
                            long utime, spsj;
                            DateTime t;
                            if (!row.ContainsKey("utime") || !row.ContainsKey("spsj")) continue;
                            if (!long.TryParse(Convert.ToString(row["utime"], CultureInfo.InvariantCulture), out utime)) continue;
                            if (!long.TryParse(Convert.ToString(row["spsj"], CultureInfo.InvariantCulture), out spsj)) continue;
                            DateTime updated = MarketCalendar.FromUnixSeconds(utime);
                            DateTime closing = MarketCalendar.FromUnixSeconds(spsj);
                            string jysj = row.ContainsKey("jysj") ? Convert.ToString(row["jysj"], CultureInfo.InvariantCulture).PadLeft(6, '0') : "";
                            if (!DateTime.TryParseExact(jysj, "HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) continue;
                            if (closing == closeStamp && updated >= closeStamp && updated < closeStamp.Date.Add(NightOpen) && t.TimeOfDay == updated.TimeOfDay)
                            {
                                double? rp = row.ContainsKey("rp") ? Formatting.ParsePositive(Convert.ToString(row["rp"], CultureInfo.InvariantCulture)) : null;
                                double? p = row.ContainsKey("p") ? Formatting.ParsePositive(Convert.ToString(row["p"], CultureInfo.InvariantCulture)) : null;
                                double? prev = row.ContainsKey("zjsj") ? Formatting.ParsePositive(Convert.ToString(row["zjsj"], CultureInfo.InvariantCulture)) : null;
                                if (rp.HasValue && p.HasValue && Math.Abs(rp.Value - p.Value) < 1e-6)
                                    result[code] = Quote.Create(rp, prev, closeStamp, "东方财富日盘收盘");
                            }
                        }
                    }
                }
                catch
                {
                }
            }
            return result;
        }

        private static Dictionary<string, Quote> FilterValid(Dictionary<string, Quote> quotes, IEnumerable<string> codes, DceSession sess, DateTime anchor)
        {
            Dictionary<string, Quote> valid = new Dictionary<string, Quote>();
            if (!sess.Start.HasValue) return valid;
            foreach (string c in codes)
            {
                Quote q;
                if (!quotes.TryGetValue(c, out q) || q == null) continue;
                if (q.Stamp < sess.Start.Value || q.Stamp > sess.End) continue;
                double age = (anchor - q.Stamp).TotalSeconds;
                if (age >= -5.0 && age <= 180.0) valid[c] = q;
            }
            return valid;
        }

        private static Dictionary<string, Tuple<Quote, Quote>> MatchPairs(string[] codes, Dictionary<string, Quote> primary, Dictionary<string, Quote> backup)
        {
            string baseCode = codes[0];
            Dictionary<string, Tuple<Quote, Quote>> fromPrimary = MatchWithNear(codes, primary.ContainsKey(baseCode) ? primary[baseCode] : null, primary, backup);
            Dictionary<string, Tuple<Quote, Quote>> fromBackup = MatchWithNear(codes, backup.ContainsKey(baseCode) ? backup[baseCode] : null, primary, backup);
            return fromPrimary.Count >= fromBackup.Count ? fromPrimary : fromBackup;
        }

        private static Dictionary<string, Tuple<Quote, Quote>> MatchWithNear(string[] codes, Quote near, Dictionary<string, Quote> primary, Dictionary<string, Quote> backup)
        {
            Dictionary<string, Tuple<Quote, Quote>> rows = new Dictionary<string, Tuple<Quote, Quote>>();
            if (near == null) return rows;
            for (int i = 1; i < codes.Length; i++)
            {
                string c = codes[i];
                Quote far = null;
                if (primary.ContainsKey(c) && Math.Abs((near.Stamp - primary[c].Stamp).TotalSeconds) <= 30.0) far = primary[c];
                else if (backup.ContainsKey(c) && Math.Abs((near.Stamp - backup[c].Stamp).TotalSeconds) <= 30.0) far = backup[c];
                if (far != null) rows[c] = Tuple.Create(near, far);
            }
            return rows;
        }

        private string ListingStatus(string code, DceSession sess)
        {
            if (_state.Listed.Contains(code)) return "已挂牌";
            if (_state.ListingDay == sess.TradeDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) return "未挂牌";
            return "挂牌待确认";
        }

        private void AddListed(IEnumerable<string> codes)
        {
            HashSet<string> set = new HashSet<string>(_state.Listed);
            foreach (string c in codes) set.Add(c);
            _state.Listed = set.OrderBy(delegate(string s) { return s; }).ToList();
        }

        private static bool IsRecess(DceSession s)
        {
            return s.Mode == "盘中休市" || s.Mode == "午间休市" || s.Mode == "夜盘休市";
        }

        private bool IsRecessColdEmpty(DceSession s)
        {
            return IsRecess(s) && _state.BaseQuote == null && _state.Rows.Count == 0;
        }

        private bool NeedsRecessFinalize(DceSession s, string sessKey)
        {
            if (!IsRecess(s)) return false;
            if (IsRecessColdEmpty(s)) return true;
            return _finalizedRecessKey != sessKey;
        }

        private List<string> DayCloseMissing(DceSession s, string[] codes)
        {
            List<string> missing = new List<string>();
            if (s.Mode != "日盘收盘" && s.Mode != "收盘" && s.Mode != "休市") return missing;
            if (codes == null || codes.Length == 0) return missing;

            string[] tradeCodes = MarketCalendar.DceMainContracts(_spec.Symbol, s.TradeDay);
            HashSet<string> tradeSet = new HashSet<string>(tradeCodes);

            string dayStr = s.TradeDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string closeIso = Formatting.FormatTimestamp(LastSessionWindow(s).Item2);
            string baseCode = codes[0];
            if (!tradeSet.Contains(baseCode) || ListingStatus(baseCode, s) == "未挂牌") return missing;

            if (_state.BaseQuote == null || _state.BaseCode != baseCode || !_state.BaseQuote.DayClose
                || _state.BaseQuote.TradeDate != dayStr || _state.BaseQuote.TimeIso != closeIso)
                missing.Add(baseCode);
            for (int i = 1; i < codes.Length; i++)
            {
                if (!tradeSet.Contains(codes[i])) continue;
                string key = baseCode + "/" + codes[i];
                DcePairCache pair;
                bool pairValid = _state.Rows.TryGetValue(key, out pair)
                    && pair != null && pair.DayClose && pair.TradeDate == dayStr
                    && pair.Near != null && pair.Far != null
                    && pair.Near.TimeIso == closeIso && pair.Far.TimeIso == closeIso;
                if (!pairValid && ListingStatus(codes[i], s) != "未挂牌")
                    missing.Add(codes[i]);
            }
            return missing;
        }

        internal List<string> GetDayCloseMissingAt(DateTime now)
        {
            lock (_lock)
            {
                EnsureLoaded();
                DceSession sess = ComputeSession(now);
                string[] codes = MarketCalendar.DceMainContracts(_spec.Symbol, sess.ContractDay);
                return DayCloseMissing(sess, codes);
            }
        }

        internal TableGroup BuildGroupAt(DateTime now)
        {
            lock (_lock)
            {
                EnsureLoaded();
                DceSession sess = ComputeSession(now);
                string[] codes = MarketCalendar.DceMainContracts(_spec.Symbol, sess.ContractDay);
                return BuildGroup(sess, codes, now);
            }
        }

        public DceSnapshotResult Snapshot(bool manual)
        {
            lock (_lock)
            {
                int curVer = Thread.VolatileRead(ref _viewVersion);
                if (curVer != _appliedViewVersion)
                {
                    _appliedViewVersion = curVer;
                    _activeSessionKey = "";
                    _finalizedRecessKey = "";
                    _lastCloseRetryTick = -999999;
                }

                EnsureLoaded();
                DateTime now = MarketCalendar.NowShanghai();
                DceSession sess = ComputeSession(now);
                string[] codes = MarketCalendar.DceMainContracts(_spec.Symbol, sess.ContractDay);
                long nowTick = MonotonicClock.ElapsedMs;
                string sessKey = sess.Mode + "|" + sess.TradeDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "|"
                    + (sess.Start.HasValue ? Formatting.FormatTimestamp(sess.Start.Value) : "");

                if (sess.Start.HasValue && (sessKey != _activeSessionKey || manual || (nowTick - _lastFetchTick) >= 4500))
                {
                    if (sessKey != _activeSessionKey) _lastListCheckTick = -999999;
                    _activeSessionKey = sessKey;
                    _lastFetchTick = nowTick;
                    RefreshActive(sess, codes);
                    SaveState();
                }
                else
                {
                    List<string> closeMissing = DayCloseMissing(sess, codes);
                    if (closeMissing.Count > 0)
                    {
                        Tuple<DateTime, DateTime> win = LastSessionWindow(sess);
                        if (now >= win.Item2.AddSeconds(120) && (manual || (nowTick - _lastCloseRetryTick) >= 120000))
                        {
                            _lastCloseRetryTick = nowTick;
                            FillDayClose(sess, codes, closeMissing, win.Item1, win.Item2);
                            SaveState();
                        }
                    }
                    else if (NeedsRecessFinalize(sess, sessKey))
                    {
                        Tuple<DateTime, DateTime> win = LastSessionWindow(sess);
                        bool coldEmpty = IsRecessColdEmpty(sess);
                        if (now >= win.Item2.AddSeconds(15) && (manual || !coldEmpty || (nowTick - _lastCloseRetryTick) >= 120000))
                        {
                            _lastCloseRetryTick = nowTick;
                            FillRecessCold(sess, codes);
                            // 已有缓存时最多收尾拉取一次即锁定，避免休市循环重试；仅缓存全空时才按 2 分钟继续重试
                            if (!IsRecessColdEmpty(sess)) _finalizedRecessKey = sessKey;
                            SaveState();
                        }
                    }
                }

                DateTime after = MarketCalendar.NowShanghai();
                DceSession afterSess = ComputeSession(after);
                string[] afterCodes = MarketCalendar.DceMainContracts(_spec.Symbol, afterSess.ContractDay);
                string afterKey = afterSess.Mode + "|" + afterSess.TradeDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "|"
                    + (afterSess.Start.HasValue ? Formatting.FormatTimestamp(afterSess.Start.Value) : "");
                double wait = (afterSess.End - after).TotalSeconds;
                if (afterSess.Start.HasValue) wait = Math.Min(wait, 5.0);
                else if (DayCloseMissing(afterSess, afterCodes).Count > 0)
                    wait = Math.Min(wait, 120.0);
                else if (NeedsRecessFinalize(afterSess, afterKey))
                {
                    Tuple<DateTime, DateTime> win = LastSessionWindow(afterSess);
                    double toReady = (win.Item2.AddSeconds(15) - after).TotalSeconds;
                    wait = Math.Min(wait, toReady > 0 ? toReady : 120.0);
                }

                TableGroup group = BuildGroup(afterSess, afterCodes, after);
                bool live = afterSess.Start.HasValue;
                bool hasError = group.StatusWarn;
                if (!hasError && group.Rows != null)
                {
                    for (int i = 0; i < group.Rows.Count; i++)
                    {
                        if (group.Rows[i].ShowWarnDot)
                        {
                            hasError = true;
                            break;
                        }
                    }
                }

                DceSnapshotResult result = new DceSnapshotResult();
                result.Group = group;
                result.TradeDate = afterSess.TradeDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                result.Mode = afterSess.Mode;
                result.NextRefreshMs = Math.Max(500, (int)Math.Round(wait * 1000.0));
                result.IsLive = live;
                result.HasError = hasError;
                return result;
            }
        }

        private void RefreshActive(DceSession sess, string[] codes)
        {
            long started = MonotonicClock.ElapsedMs;
            Dictionary<string, Quote> backup = new Dictionary<string, Quote>();
            bool needLookup = codes.Any(delegate(string c) { return ListingStatus(c, sess) == "挂牌待确认"; });
            bool refreshedList = needLookup && (started - _lastListCheckTick >= 60000);
            if (refreshedList)
            {
                _lastListCheckTick = started;
                backup = QueryEastMoneyValid(sess, codes, null);
            }
            List<string> listed = codes.Where(delegate(string c) { return ListingStatus(c, sess) == "已挂牌"; }).ToList();
            List<string> targets = codes.Where(delegate(string c) { return listed.Contains(c) || (refreshedList && ListingStatus(c, sess) == "挂牌待确认"); }).ToList();

            Dictionary<string, Quote> primary = new Dictionary<string, Quote>();
            if (targets.Count > 0)
            {
                Dictionary<string, Quote> sinaRaw = FetchSina(targets, sess);
                primary = FilterValid(sinaRaw, targets, sess, MarketCalendar.NowShanghai());
                if (primary.Count > 0) AddListed(primary.Keys);
            }
            Dictionary<string, Tuple<Quote, Quote>> pairs = MatchPairs(codes, primary, backup);
            if (!refreshedList && pairs.Count < Math.Max(0, listed.Count - 1))
            {
                backup = QueryEastMoneyValid(sess, listed, null);
                pairs = MatchPairs(codes, primary, backup);
            }

            _currentPairs.Clear();
            _currentBase = null;
            string baseCode = codes[0];
            Quote nearQuote = pairs.Count > 0 ? pairs.Values.First().Item1
                : (primary.ContainsKey(baseCode) ? primary[baseCode] : (backup.ContainsKey(baseCode) ? backup[baseCode] : null));
            string sessIso = Formatting.FormatTimestamp(sess.Start.Value);
            string dayStr = sess.TradeDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            if (nearQuote != null)
            {
                string stampIso = Formatting.FormatTimestamp(nearQuote.Stamp);
                if (_state.BaseQuote == null || _state.BaseCode != baseCode || string.CompareOrdinal(stampIso, _state.BaseQuote.TimeIso) >= 0)
                {
                    _currentBase = baseCode;
                    _state.BaseCode = baseCode;
                    SavedQuote sq = SavedQuote.FromQuote(nearQuote, sess.Mode, false);
                    sq.SessionIso = sessIso;
                    sq.TradeDate = dayStr;
                    _state.BaseQuote = sq;
                }
            }
            foreach (KeyValuePair<string, Tuple<Quote, Quote>> kv in pairs)
            {
                string key = baseCode + "/" + kv.Key;
                SavedQuote nearSq = SavedQuote.FromQuote(kv.Value.Item1, sess.Mode, false);
                SavedQuote farSq = SavedQuote.FromQuote(kv.Value.Item2, sess.Mode, false);
                DcePairCache old;
                if (_state.Rows.TryGetValue(key, out old) && old != null && old.Near != null && old.Far != null)
                {
                    if (string.CompareOrdinal(nearSq.TimeIso, old.Near.TimeIso) < 0 || string.CompareOrdinal(farSq.TimeIso, old.Far.TimeIso) < 0)
                        continue;
                }
                _currentPairs.Add(key);
                _state.Rows[key] = new DcePairCache { Near = nearSq, Far = farSq, SessionIso = sessIso, TradeDate = dayStr, DayClose = false };
            }
        }

        private Dictionary<string, Quote> QueryEastMoneyValid(DceSession sess, IEnumerable<string> codes, DateTime? fixedAnchor)
        {
            Tuple<Dictionary<string, Quote>, bool> res = FetchEastMoney();
            Dictionary<string, Quote> all = res.Item1;
            if (all.Count > 0)
            {
                string monthPrefix = string.Format(CultureInfo.InvariantCulture, "{0}{1:yyMM}", _spec.Symbol, sess.TradeDay);
                HashSet<string> merged = new HashSet<string>(_state.Listed);
                foreach (string c in all.Keys) merged.Add(c);
                _state.Listed = merged.Where(delegate(string c) { return string.CompareOrdinal(c, monthPrefix) >= 0; }).OrderBy(delegate(string s) { return s; }).ToList();
            }
            if (res.Item2 && sess.Start.HasValue && all.Values.Any(delegate(Quote q) { return q != null && q.Stamp >= sess.Start.Value && q.Stamp <= sess.End; }))
            {
                _state.ListingDay = sess.TradeDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            DateTime anchor = fixedAnchor.HasValue ? fixedAnchor.Value : MarketCalendar.NowShanghai();
            return FilterValid(all, codes, sess, anchor);
        }

        private void FillDayClose(DceSession sess, string[] codes, List<string> missing, DateTime start, DateTime close)
        {
            Dictionary<string, Quote> quotes = FetchDayCloses(missing, close);
            if (quotes.Count == 0) return;
            AddListed(quotes.Keys);
            string sessIso = Formatting.FormatTimestamp(start);
            string closeIso = Formatting.FormatTimestamp(close);
            string dayStr = sess.TradeDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string baseCode = codes[0];
            if (quotes.ContainsKey(baseCode))
            {
                _state.BaseCode = baseCode;
                SavedQuote bq = SavedQuote.FromQuote(quotes[baseCode], "日盘收盘", true);
                bq.SessionIso = sessIso;
                bq.TradeDate = dayStr;
                bq.DayClose = true;
                _state.BaseQuote = bq;
            }
            // 严格校验近月收盘价属于目标交易日与目标收盘时间，防止跨日错配
            if (_state.BaseQuote == null || !_state.BaseQuote.DayClose || _state.BaseCode != baseCode
                || _state.BaseQuote.TradeDate != dayStr || _state.BaseQuote.TimeIso != closeIso)
                return;
            for (int i = 1; i < codes.Length; i++)
            {
                string c = codes[i];
                if (!quotes.ContainsKey(c)) continue;
                SavedQuote farSq = SavedQuote.FromQuote(quotes[c], "日盘收盘", true);
                if (farSq.TimeIso != closeIso) continue;
                _state.Rows[baseCode + "/" + c] = new DcePairCache
                {
                    Near = _state.BaseQuote,
                    Far = farSq,
                    SessionIso = sessIso,
                    TradeDate = dayStr,
                    DayClose = true
                };
            }
        }

        private bool FillRecessCold(DceSession sess, string[] codes)
        {
            Tuple<DateTime, DateTime> win = LastSessionWindow(sess);
            DceSession lastSess = new DceSession
            {
                Mode = sess.Mode == "夜盘休市" ? "夜盘" : "日盘",
                TradeDay = sess.TradeDay,
                ContractDay = sess.ContractDay,
                Start = win.Item1,
                End = win.Item2
            };
            Dictionary<string, Quote> primary = FilterValid(FetchSina(codes, lastSess), codes, lastSess, win.Item2);
            Dictionary<string, Quote> backup = new Dictionary<string, Quote>();
            if (primary.Count < codes.Length)
                backup = QueryEastMoneyValid(lastSess, codes, win.Item2);
            if (primary.Count > 0) AddListed(primary.Keys);

            Dictionary<string, Tuple<Quote, Quote>> pairs = MatchPairs(codes, primary, backup);
            string baseCode = codes[0];
            Quote nearQuote = pairs.Count > 0 ? pairs.Values.First().Item1
                : (primary.ContainsKey(baseCode) ? primary[baseCode] : (backup.ContainsKey(baseCode) ? backup[baseCode] : null));
            string sessIso = Formatting.FormatTimestamp(win.Item1);
            string dayStr = sess.TradeDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            bool hasValid = (nearQuote != null || pairs.Count > 0);
            if (nearQuote != null)
            {
                string stampIso = Formatting.FormatTimestamp(nearQuote.Stamp);
                if (_state.BaseQuote == null || _state.BaseCode != baseCode
                    || string.CompareOrdinal(stampIso, _state.BaseQuote.TimeIso) >= 0)
                {
                    _state.BaseCode = baseCode;
                    SavedQuote sq = SavedQuote.FromQuote(nearQuote, lastSess.Mode, false);
                    sq.SessionIso = sessIso;
                    sq.TradeDate = dayStr;
                    _state.BaseQuote = sq;
                }
            }
            foreach (KeyValuePair<string, Tuple<Quote, Quote>> kv in pairs)
            {
                string key = baseCode + "/" + kv.Key;
                SavedQuote nearSq = SavedQuote.FromQuote(kv.Value.Item1, lastSess.Mode, false);
                SavedQuote farSq = SavedQuote.FromQuote(kv.Value.Item2, lastSess.Mode, false);
                DcePairCache old;
                if (_state.Rows.TryGetValue(key, out old) && old != null && old.Near != null && old.Far != null)
                {
                    if (string.CompareOrdinal(nearSq.TimeIso, old.Near.TimeIso) < 0
                        || string.CompareOrdinal(farSq.TimeIso, old.Far.TimeIso) < 0)
                        continue;
                }
                _state.Rows[key] = new DcePairCache
                {
                    Near = nearSq,
                    Far = farSq,
                    SessionIso = sessIso,
                    TradeDate = dayStr,
                    DayClose = false
                };
            }
            return hasValid;
        }

        private static bool IsValidCachedPair(DcePairCache pair)
        {
            if (pair == null || pair.Near == null || pair.Far == null) return false;
            if (!pair.DayClose) return true;
            if (string.IsNullOrEmpty(pair.TradeDate)) return false;
            string expectedClose = pair.TradeDate + " 15:00:00";
            return pair.Near.TimeIso == expectedClose && pair.Far.TimeIso == expectedClose;
        }

        private TableGroup BuildGroup(DceSession sess, string[] codes, DateTime now)
        {
            string baseCode = codes[0];
            bool baseEst;
            DateTime baseDeadline = MarketCalendar.PersonalHoldingDeadline(baseCode, out baseEst);
            Tuple<DateTime, DateTime> win = sess.Start.HasValue ? Tuple.Create(sess.Start.Value, now) : LastSessionWindow(sess);
            string startIso = Formatting.FormatTimestamp(win.Item1);
            DateTime anchor = win.Item2;
            string dayStr = sess.TradeDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            TableGroup group = new TableGroup();
            group.Name = _spec.DisplayName;
            group.Code = baseCode;

            if (_state.BaseQuote != null && _state.BaseCode == baseCode)
            {
                bool fresh = IsSavedFresh(_state.BaseQuote.TradeDate, _state.BaseQuote.SessionIso, _state.BaseQuote.DayClose,
                    _state.BaseQuote.ParsedTime(), sess, startIso, dayStr, anchor, _currentBase == baseCode);
                group.PriceText = Formatting.FormatNumber(_state.BaseQuote.Price, _spec.PriceDigits, false, "");
                group.ChangePctText = Formatting.FormatNumber(_state.BaseQuote.ChangePct, 2, true, "%");
                group.ChangePctValue = _state.BaseQuote.ChangePct;
                group.StatusOrTimeText = fresh
                    ? (_state.BaseQuote.TimeIso.Length >= 19 ? _state.BaseQuote.TimeIso.Substring(11, 8) : _state.BaseQuote.TimeIso)
                    : "上次有效";
                group.StatusWarn = !fresh;
                group.ToolTipText = string.Format("涨跌额 {0}\n{1} · {2}",
                    Formatting.FormatNumber(_state.BaseQuote.Change, _spec.ChangeDigits, true, ""), _state.BaseQuote.Source, _state.BaseQuote.TimeIso);
            }
            else
            {
                string st = ListingStatus(baseCode, sess);
                group.PriceText = "—";
                group.ChangePctText = "—";
                group.StatusOrTimeText = st == "已挂牌" ? "暂无报价" : st;
                group.StatusWarn = true;
                group.ToolTipText = group.StatusOrTimeText;
            }

            for (int i = 1; i < codes.Length; i++)
            {
                string code = codes[i];
                bool farEst;
                DateTime farDeadline = MarketCalendar.PersonalHoldingDeadline(code, out farEst);
                bool estimated = farEst || baseEst;
                int days = (farDeadline - baseDeadline).Days;
                string holdingWin = string.Format("个人持仓截止日 · {0} {1:yyyy-MM-dd} · {2} {3:yyyy-MM-dd}",
                    baseCode, baseDeadline, code, farDeadline);

                TableRowItem item = new TableRowItem();
                item.Code = code;
                item.DaysText = days.ToString(CultureInfo.InvariantCulture);
                item.DaysToolTip = holdingWin;
                item.AnnualToolTip = estimated ? "交易日历尚未覆盖持仓截止日，跨期天数及年化贴水为预估" : "年化贴水";

                string key = baseCode + "/" + code;
                DcePairCache pair;
                if (_state.Rows.TryGetValue(key, out pair) && IsValidCachedPair(pair))
                {
                    DateTime stampDt = pair.Near.ParsedTime() <= pair.Far.ParsedTime() ? pair.Near.ParsedTime() : pair.Far.ParsedTime();
                    bool fresh = IsSavedFresh(pair.TradeDate, pair.SessionIso, pair.DayClose, stampDt,
                        sess, startIso, dayStr, anchor, _currentPairs.Contains(key));
                    double basis = pair.Near.Price - pair.Far.Price;
                    double basisPct = basis / pair.Near.Price * 100.0;
                    double? annual = days > 0 ? (double?)(basis / pair.Near.Price * 36500.0 / days) : null;

                    item.PriceText = Formatting.FormatNumber(pair.Far.Price, _spec.PriceDigits, false, "");
                    item.ChangePctText = Formatting.FormatNumber(pair.Far.ChangePct, 2, true, "%");
                    item.ChangePctValue = pair.Far.ChangePct;
                    item.BasisText = Formatting.FormatNumber(basis, _spec.PriceDigits, true, "");
                    item.AnnualText = Formatting.FormatNumber(annual, 2, true, "%");
                    item.ShowWarnDot = !fresh;

                    List<string> tips = new List<string>();
                    if (!fresh) tips.Add("上次有效");
                    tips.Add("涨跌额 " + Formatting.FormatNumber(pair.Far.Change, _spec.ChangeDigits, true, ""));
                    tips.Add(string.Format("交易日 {0} · 贴水率 {1}", pair.TradeDate, Formatting.FormatNumber(basisPct, 2, true, "%")));
                    tips.Add(holdingWin);
                    tips.Add(string.Format("{0} · {1} · {2} · {3}", baseCode, Formatting.FormatNumber(pair.Near.Price, _spec.PriceDigits, false, ""), pair.Near.Source, pair.Near.TimeIso));
                    tips.Add(string.Format("{0} · {1} · {2}", code, pair.Far.Source, pair.Far.TimeIso));
                    item.ToolTipText = string.Join("\n", tips);
                }
                else
                {
                    string st = ListingStatus(code, sess);
                    item.PriceText = "—";
                    item.ChangePctText = "—";
                    item.BasisText = "—";
                    item.AnnualText = "—";
                    item.ShowWarnDot = true;
                    item.ToolTipText = (st == "已挂牌" ? "暂无报价" : st) + "\n" + holdingWin;
                }
                group.Rows.Add(item);
            }
            return group;
        }

        private static bool IsSavedFresh(string tradeDate, string sessionIso, bool dayClose, DateTime stamp,
            DceSession sess, string startIso, string dayStr, DateTime anchor, bool current)
        {
            if ((sess.Mode == "日盘收盘" || sess.Mode == "收盘" || sess.Mode == "休市") && !dayClose)
                return false;
            double age = (anchor - stamp).TotalSeconds;
            return tradeDate == dayStr && sessionIso == startIso && (!sess.Start.HasValue || current)
                && age >= -5.0 && age <= 180.0;
        }
    }
}
