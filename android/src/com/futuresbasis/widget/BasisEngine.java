package com.futuresbasis.widget;

import com.futuresbasis.widget.Models.BasisCatalog;
import com.futuresbasis.widget.Models.BasisSnapshotView;
import com.futuresbasis.widget.Models.DateTerm;
import com.futuresbasis.widget.Models.FileUtil;
import com.futuresbasis.widget.Models.Formatting;
import com.futuresbasis.widget.Models.MarketCalendar;
import com.futuresbasis.widget.Models.MonotonicClock;
import com.futuresbasis.widget.Models.Quote;
import com.futuresbasis.widget.Models.ShanghaiTime;
import com.futuresbasis.widget.Models.TableGroup;
import com.futuresbasis.widget.Models.TableRowItem;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.Proxy;
import java.net.URL;
import java.nio.charset.Charset;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collection;
import java.util.Collections;
import java.util.HashMap;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.Callable;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import java.util.concurrent.ThreadFactory;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

import javax.xml.parsers.DocumentBuilderFactory;
import org.w3c.dom.Document;
import org.w3c.dom.Element;
import org.w3c.dom.NodeList;

public final class BasisEngine {

    private BasisEngine() {}

    // Snapshot workers wait for quote requests. Their queues must be independent.
    static final ExecutorService IO_POOL = newPool("basis-worker-", 6);
    private static final ExecutorService QUOTE_POOL = newPool("basis-quote-", 6);

    private static ExecutorService newPool(final String prefix, int size) {
        return Executors.newFixedThreadPool(size, new ThreadFactory() {
            private final AtomicInteger seq = new AtomicInteger(1);

            @Override
            public Thread newThread(Runnable task) {
                Thread thread = new Thread(task, prefix + seq.getAndIncrement());
                thread.setDaemon(true);
                return thread;
            }
        });
    }

    static final class Engines {
        private static Engines shared;
        final File baseDir;
        final IndexBasisEngine index;
        final DceBasisEngine iron;
        final DceBasisEngine meal;

        private Engines(File dir) {
            baseDir = dir;
            MarketCalendar.configureCacheFile(new File(dir, "holidays_cache.json"));
            File cache = new File(dir, "basis_cache");
            index = new IndexBasisEngine(new File(cache, "index_basis_native.json"));
            iron = new DceBasisEngine(DceCommoditySpec.IRON, new File(cache, DceCommoditySpec.IRON.cacheFileName));
            meal = new DceBasisEngine(DceCommoditySpec.MEAL, new File(cache, DceCommoditySpec.MEAL.cacheFileName));
        }

        static synchronized Engines get(File dir) {
            if (shared == null || !shared.baseDir.equals(dir)) shared = new Engines(dir);
            return shared;
        }

        void invalidateViews() {
            index.invalidateView();
            iron.invalidateView();
            meal.invalidateView();
        }
    }

    public static final class HttpResult {
        public final boolean ok;
        public final String body;
        public final int statusCode;

        public HttpResult(boolean ok, String body, int statusCode) {
            this.ok = ok;
            this.body = body;
            this.statusCode = statusCode;
        }
    }

    public static final class QuoteHttp {
        private static final int TIMEOUT_MS = 5000;
        private static final Charset GB18030 = resolveCharset("GB18030");
        private static final Charset GBK = resolveCharset("GBK");

        private QuoteHttp() {}

        private static Charset resolveCharset(String name) {
            try {
                return Charset.forName(name);
            } catch (Exception ex) {
                return StandardCharsets.UTF_8;
            }
        }

        private static byte[] readStream(InputStream is) throws IOException {
            ByteArrayOutputStream out = new ByteArrayOutputStream(4096);
            byte[] buf = new byte[4096];
            int n;
            while ((n = is.read(buf)) != -1) {
                if (n > 8 * 1024 * 1024 - out.size()) throw new IOException("行情响应过大");
                out.write(buf, 0, n);
            }
            return out.toByteArray();
        }

        private static byte[] fetchOnce(String urlStr, boolean direct) throws IOException {
            URL url = new URL(urlStr);
            HttpURLConnection conn = (HttpURLConnection) (direct ? url.openConnection(Proxy.NO_PROXY) : url.openConnection());
            conn.setConnectTimeout(TIMEOUT_MS);
            conn.setReadTimeout(TIMEOUT_MS);
            conn.setInstanceFollowRedirects(true);
            conn.setRequestMethod("GET");
            conn.setRequestProperty("User-Agent", "Mozilla/5.0");
            conn.setRequestProperty("Referer", "https://finance.sina.com.cn/");
            try {
                int code = conn.getResponseCode();
                if (code < 200 || code >= 300) {
                    throw new IOException("HTTP " + code);
                }
                InputStream is = conn.getInputStream();
                try {
                    return readStream(is);
                } finally {
                    try { is.close(); } catch (IOException ignored) {}
                }
            } finally {
                conn.disconnect();
            }
        }

        public static byte[] getBytes(String url) throws IOException {
            IOException last = null;
            boolean[] modes = new boolean[] { false, true };
            for (boolean direct : modes) {
                try {
                    return fetchOnce(url, direct);
                } catch (IOException ex) {
                    last = ex;
                }
            }
            throw last != null ? last : new IOException("请求失败");
        }

        public static String getGb18030(String url) throws IOException {
            return new String(getBytes(url), GB18030);
        }

        public static String getGbk(String url) throws IOException {
            return new String(getBytes(url), GBK);
        }

        public static String getUtf8(String url) throws IOException {
            return new String(getBytes(url), StandardCharsets.UTF_8);
        }

        public static Map<String, Object> getJsonObject(String url) throws IOException {
            return MiniJson.parseObject(getUtf8(url));
        }

        public static HttpResult tryGetUtf8(String urlStr) {
            int lastCode = 0;
            boolean[] modes = new boolean[] { false, true };
            for (boolean direct : modes) {
                HttpURLConnection conn = null;
                try {
                    URL url = new URL(urlStr);
                    conn = (HttpURLConnection) (direct ? url.openConnection(Proxy.NO_PROXY) : url.openConnection());
                    conn.setConnectTimeout(TIMEOUT_MS);
                    conn.setReadTimeout(TIMEOUT_MS);
                    conn.setInstanceFollowRedirects(true);
                    conn.setRequestMethod("GET");
                    conn.setRequestProperty("User-Agent", "Mozilla/5.0");
                    int code = conn.getResponseCode();
                    lastCode = code;
                    if (code >= 200 && code < 300) {
                        InputStream is = conn.getInputStream();
                        try {
                            String body = new String(readStream(is), StandardCharsets.UTF_8);
                            return new HttpResult(true, body, code);
                        } finally {
                            try { is.close(); } catch (IOException ignored) {}
                        }
                    }
                    if (code == 404) {
                        return new HttpResult(false, null, 404);
                    }
                } catch (Exception ignored) {
                } finally {
                    if (conn != null) conn.disconnect();
                }
            }
            return new HttpResult(false, null, lastCode);
        }
    }

    public interface UrlFetcher {
        HttpResult fetch(String url);
    }

    public static final class HolidaySyncService {
        private static final Object SYNC_LOCK = new Object();
        private static final String[] MIRROR_TEMPLATES = new String[] {
            "https://fastly.jsdelivr.net/gh/NateScarlet/holiday-cn@master/%d.json",
            "https://cdn.jsdelivr.net/gh/NateScarlet/holiday-cn@master/%d.json",
            "https://gcore.jsdelivr.net/gh/NateScarlet/holiday-cn@master/%d.json",
            "https://raw.githubusercontent.com/NateScarlet/holiday-cn/master/%d.json"
        };

        private HolidaySyncService() {}

        public static boolean syncMissingYears(ShanghaiTime now, boolean force) {
            return syncMissingYears(now, force, new UrlFetcher() {
                @Override
                public HttpResult fetch(String url) {
                    return QuoteHttp.tryGetUtf8(url);
                }
            });
        }

        public static boolean syncMissingYears(ShanghaiTime now, boolean force, UrlFetcher fetcher) {
            synchronized (SYNC_LOCK) {
                List<Integer> pending = MarketCalendar.getYearsNeedingFetch(now, force);
                if (pending.isEmpty()) return false;

                boolean anyUpdated = false;
                for (Integer yearObj : pending) {
                    int year = yearObj.intValue();
                    boolean loaded = false;
                    for (String tmpl : MIRROR_TEMPLATES) {
                        String url = String.format(Locale.US, tmpl, year);
                        HttpResult res = null;
                        try {
                            res = fetcher.fetch(url);
                        } catch (Exception ignored) {
                        }
                        if (res != null && res.ok && res.body != null && !res.body.isEmpty()) {
                            List<ShanghaiTime> dates = MarketCalendar.parseHolidayCnJson(res.body, year);
                            if (dates != null) {
                                if (MarketCalendar.mergeYearHolidays(year, dates, now)) {
                                    anyUpdated = true;
                                }
                                loaded = true;
                                break;
                            }
                        }
                    }
                    if (!loaded) {
                        MarketCalendar.markYearChecked(year, now);
                    }
                }
                return anyUpdated;
            }
        }
    }

    static final class SavedQuote {
        double price;
        Double previous;
        Double change;
        Double changePct;
        String timeIso;
        String source;
        String kind;
        boolean confirmedClose;
        int changeBasisVersion;
        String sessionIso;
        String tradeDate;
        boolean dayClose;
        SavedQuote spot;

        ShanghaiTime parsedTime() {
            return ShanghaiTime.parseTimestamp(timeIso);
        }

        static SavedQuote fromQuote(Quote q, String kind, boolean confirmedClose) {
            SavedQuote s = new SavedQuote();
            s.price = Formatting.roundAwayFromZero(q.price, 2);
            s.previous = (q.previous != null && !Double.isNaN(q.previous.doubleValue()) && !Double.isInfinite(q.previous.doubleValue()) && q.previous.doubleValue() > 0.0)
                ? Double.valueOf(Formatting.roundAwayFromZero(q.previous.doubleValue(), 4)) : null;
            s.change = q.change != null ? Double.valueOf(Formatting.roundAwayFromZero(q.change.doubleValue(), 2)) : null;
            s.changePct = q.changePct != null ? Double.valueOf(Formatting.roundAwayFromZero(q.changePct.doubleValue(), 2)) : null;
            s.timeIso = q.stamp.formatTimestamp();
            s.source = q.source;
            s.kind = kind;
            s.confirmedClose = confirmedClose;
            return s;
        }

        Map<String, Object> toMap() {
            Map<String, Object> m = new LinkedHashMap<String, Object>();
            m.put("Price", Double.valueOf(price));
            if (previous != null) m.put("Previous", previous);
            m.put("Change", change);
            m.put("ChangePct", changePct);
            m.put("TimeIso", timeIso);
            m.put("Source", source);
            m.put("Kind", kind);
            m.put("ConfirmedClose", Boolean.valueOf(confirmedClose));
            m.put("ChangeBasisVersion", Integer.valueOf(changeBasisVersion));
            if (sessionIso != null) m.put("SessionIso", sessionIso);
            if (tradeDate != null) m.put("TradeDate", tradeDate);
            m.put("DayClose", Boolean.valueOf(dayClose));
            if (spot != null) m.put("Spot", spot.toMap());
            return m;
        }

        @SuppressWarnings("unchecked")
        static SavedQuote fromMap(Map<String, Object> m) {
            if (m == null) return null;
            Double p = Formatting.asDouble(m.get("Price"));
            if (p == null) return null;
            SavedQuote s = new SavedQuote();
            s.price = p.doubleValue();
            s.previous = Formatting.asDouble(m.get("Previous"));
            s.change = Formatting.asDouble(m.get("Change"));
            s.changePct = Formatting.asDouble(m.get("ChangePct"));
            s.timeIso = m.get("TimeIso") != null ? String.valueOf(m.get("TimeIso")) : "";
            s.source = m.get("Source") != null ? String.valueOf(m.get("Source")) : "";
            s.kind = m.get("Kind") != null ? String.valueOf(m.get("Kind")) : "";
            Object cc = m.get("ConfirmedClose");
            s.confirmedClose = (cc instanceof Boolean) && ((Boolean) cc).booleanValue();
            s.changeBasisVersion = Formatting.asInt(m.get("ChangeBasisVersion"), 0);
            s.sessionIso = m.get("SessionIso") != null ? String.valueOf(m.get("SessionIso")) : null;
            s.tradeDate = m.get("TradeDate") != null ? String.valueOf(m.get("TradeDate")) : null;
            Object dc = m.get("DayClose");
            s.dayClose = (dc instanceof Boolean) && ((Boolean) dc).booleanValue();
            Object sp = m.get("Spot");
            if (sp instanceof Map<?, ?>) {
                s.spot = fromMap((Map<String, Object>) sp);
            }
            return s;
        }
    }

    static final class IndexCacheState {
        String listingDay;
        Map<String, String> contracts = new LinkedHashMap<String, String>();
        Map<String, SavedQuote> spots = new LinkedHashMap<String, SavedQuote>();
        Map<String, SavedQuote> rows = new LinkedHashMap<String, SavedQuote>();

        Map<String, Object> toMap() {
            Map<String, Object> m = new LinkedHashMap<String, Object>();
            m.put("ListingDay", listingDay);
            m.put("Contracts", contracts);
            Map<String, Object> spMap = new LinkedHashMap<String, Object>();
            for (Map.Entry<String, SavedQuote> kv : spots.entrySet()) {
                if (kv.getValue() != null) spMap.put(kv.getKey(), kv.getValue().toMap());
            }
            m.put("Spots", spMap);
            Map<String, Object> rwMap = new LinkedHashMap<String, Object>();
            for (Map.Entry<String, SavedQuote> kv : rows.entrySet()) {
                if (kv.getValue() != null) rwMap.put(kv.getKey(), kv.getValue().toMap());
            }
            m.put("Rows", rwMap);
            return m;
        }

        @SuppressWarnings("unchecked")
        static IndexCacheState fromMap(Map<String, Object> m) {
            IndexCacheState st = new IndexCacheState();
            if (m == null) return st;
            if (m.get("ListingDay") != null) st.listingDay = String.valueOf(m.get("ListingDay"));
            Object cObj = m.get("Contracts");
            if (cObj instanceof Map<?, ?>) {
                for (Map.Entry<?, ?> kv : ((Map<?, ?>) cObj).entrySet()) {
                    if (kv.getKey() != null && kv.getValue() != null) {
                        st.contracts.put(String.valueOf(kv.getKey()), String.valueOf(kv.getValue()));
                    }
                }
            }
            Object sObj = m.get("Spots");
            if (sObj instanceof Map<?, ?>) {
                for (Map.Entry<?, ?> kv : ((Map<?, ?>) sObj).entrySet()) {
                    if (kv.getKey() != null && kv.getValue() instanceof Map<?, ?>) {
                        SavedQuote q = SavedQuote.fromMap((Map<String, Object>) kv.getValue());
                        if (q != null) st.spots.put(String.valueOf(kv.getKey()), q);
                    }
                }
            }
            Object rObj = m.get("Rows");
            if (rObj instanceof Map<?, ?>) {
                for (Map.Entry<?, ?> kv : ((Map<?, ?>) rObj).entrySet()) {
                    if (kv.getKey() != null && kv.getValue() instanceof Map<?, ?>) {
                        SavedQuote q = SavedQuote.fromMap((Map<String, Object>) kv.getValue());
                        if (q != null) st.rows.put(String.valueOf(kv.getKey()), q);
                    }
                }
            }
            return st;
        }
    }

    static final class DcePairCache {
        SavedQuote near;
        SavedQuote far;
        String sessionIso;
        String tradeDate;
        boolean dayClose;

        Map<String, Object> toMap() {
            Map<String, Object> m = new LinkedHashMap<String, Object>();
            if (near != null) m.put("Near", near.toMap());
            if (far != null) m.put("Far", far.toMap());
            m.put("SessionIso", sessionIso);
            m.put("TradeDate", tradeDate);
            m.put("DayClose", Boolean.valueOf(dayClose));
            return m;
        }

        @SuppressWarnings("unchecked")
        static DcePairCache fromMap(Map<String, Object> m) {
            if (m == null) return null;
            DcePairCache p = new DcePairCache();
            if (m.get("Near") instanceof Map<?, ?>) p.near = SavedQuote.fromMap((Map<String, Object>) m.get("Near"));
            if (m.get("Far") instanceof Map<?, ?>) p.far = SavedQuote.fromMap((Map<String, Object>) m.get("Far"));
            p.sessionIso = m.get("SessionIso") != null ? String.valueOf(m.get("SessionIso")) : null;
            p.tradeDate = m.get("TradeDate") != null ? String.valueOf(m.get("TradeDate")) : null;
            Object dc = m.get("DayClose");
            p.dayClose = (dc instanceof Boolean) && ((Boolean) dc).booleanValue();
            return p;
        }
    }

    static final class DceCacheState {
        List<String> listed = new ArrayList<String>();
        String listingDay;
        String baseCode;
        SavedQuote baseQuote;
        Map<String, DcePairCache> rows = new LinkedHashMap<String, DcePairCache>();

        Map<String, Object> toMap() {
            Map<String, Object> m = new LinkedHashMap<String, Object>();
            m.put("Listed", listed);
            m.put("ListingDay", listingDay);
            m.put("BaseCode", baseCode);
            if (baseQuote != null) m.put("BaseQuote", baseQuote.toMap());
            Map<String, Object> rMap = new LinkedHashMap<String, Object>();
            for (Map.Entry<String, DcePairCache> kv : rows.entrySet()) {
                if (kv.getValue() != null) rMap.put(kv.getKey(), kv.getValue().toMap());
            }
            m.put("Rows", rMap);
            return m;
        }

        @SuppressWarnings("unchecked")
        static DceCacheState fromMap(Map<String, Object> m) {
            DceCacheState st = new DceCacheState();
            if (m == null) return st;
            Object lObj = m.get("Listed");
            if (lObj instanceof List<?>) {
                for (Object item : (List<?>) lObj) {
                    if (item != null) st.listed.add(String.valueOf(item));
                }
            }
            if (m.get("ListingDay") != null) st.listingDay = String.valueOf(m.get("ListingDay"));
            if (m.get("BaseCode") != null) st.baseCode = String.valueOf(m.get("BaseCode"));
            if (m.get("BaseQuote") instanceof Map<?, ?>) {
                st.baseQuote = SavedQuote.fromMap((Map<String, Object>) m.get("BaseQuote"));
            }
            Object rObj = m.get("Rows");
            if (rObj instanceof Map<?, ?>) {
                for (Map.Entry<?, ?> kv : ((Map<?, ?>) rObj).entrySet()) {
                    if (kv.getKey() != null && kv.getValue() instanceof Map<?, ?>) {
                        DcePairCache pair = DcePairCache.fromMap((Map<String, Object>) kv.getValue());
                        if (pair != null) st.rows.put(String.valueOf(kv.getKey()), pair);
                    }
                }
            }
            return st;
        }
    }

    public static final class IndexBasisEngine {
        static final int PREV_SETTLE_CHANGE_BASIS_VERSION = 2;

        private static final Pattern CONTRACT_REGEX = Pattern.compile("^(IH|IF|IC|IM)\\d{2}(0[1-9]|1[012])$");
        private static final Pattern TENCENT_REGEX = Pattern.compile("v_(\\w+)=\"([^\"]*)\"");
        private static final Pattern SINA_REGEX = Pattern.compile("hq_str_(\\w+)=\"([^\"]*)\"");

        private static final Map<String, String> PRODUCT_SPOT_SYMBOLS = buildSpotMap();
        private static final Map<String, String> PRODUCT_DISPLAY_NAMES = buildNameMap();

        private static final int OPEN_SEC = 9 * 3600 + 30 * 60;
        private static final int LUNCH_SEC = 11 * 3600 + 30 * 60;
        private static final int LUNCH_CONFIRM_SEC = 11 * 3600 + 30 * 60 + 18;
        private static final int RESUME_SEC = 13 * 3600;
        private static final int CLOSE_SEC = 15 * 3600;
        private static final int CLOSE_CONFIRM_SEC = 15 * 3600 + 2 * 60;
        private static final int LUNCH_UPGRADE_MIN_SEC = 11 * 3600 + 29 * 60;

        private static Map<String, String> buildSpotMap() {
            Map<String, String> m = new LinkedHashMap<String, String>();
            m.put("IH", "sh000016");
            m.put("IF", "sh000300");
            m.put("IC", "sh000905");
            m.put("IM", "sh000852");
            return Collections.unmodifiableMap(m);
        }

        private static Map<String, String> buildNameMap() {
            Map<String, String> m = new LinkedHashMap<String, String>();
            m.put("IH", "上证50");
            m.put("IF", "沪深300");
            m.put("IC", "中证500");
            m.put("IM", "中证1000");
            return Collections.unmodifiableMap(m);
        }

        private final Object lock = new Object();
        private final File cacheFile;
        private IndexCacheState state;
        private String lastKey = "";
        private String listingAttemptDay = "";
        private long listingAttemptTick;
        private int lunchAttempts = 0;
        private long lastFetchTick = -999999L;
        private BasisSnapshotView lastView;
        private final AtomicInteger viewVersion = new AtomicInteger(0);
        private int appliedViewVersion = 0;

        public IndexBasisEngine(File cacheFile) {
            this.cacheFile = cacheFile;
        }

        public void invalidateView() {
            viewVersion.incrementAndGet();
        }

        void ensureLoaded() {
            if (state != null) return;
            try {
                if (cacheFile != null && cacheFile.exists()) {
                    state = IndexCacheState.fromMap(MiniJson.parseObject(FileUtil.readUtf8(cacheFile)));
                }
            } catch (Exception ignored) {
                state = null;
            }
            if (state == null) state = new IndexCacheState();
            for (SavedQuote row : state.rows.values()) {
                if (row != null && row.changeBasisVersion < PREV_SETTLE_CHANGE_BASIS_VERSION) {
                    row.change = null;
                    row.changePct = null;
                }
            }
        }

        private void saveState() {
            if (cacheFile == null || state == null) return;
            FileUtil.writeUtf8Atomic(cacheFile, MiniJson.stringify(state.toMap()));
        }

        private static final class SessionInfo {
            final String mode;
            final ShanghaiTime targetDay;
            final double waitSec;

            SessionInfo(String mode, ShanghaiTime targetDay, double waitSec) {
                this.mode = mode;
                this.targetDay = targetDay;
                this.waitSec = waitSec;
            }
        }

        private static SessionInfo computeSession(ShanghaiTime now) {
            ShanghaiTime day = now.dateOnly();
            int clock = now.secondsOfDay();
            ShanghaiTime targetDay;
            if (MarketCalendar.isTradingDay(day)) {
                if (clock < OPEN_SEC) {
                    return new SessionInfo("收盘", MarketCalendar.adjacentTradingDay(day, -1),
                        ShanghaiTime.diffSeconds(day.withSecondsOfDay(OPEN_SEC), now));
                }
                if (clock < LUNCH_SEC) {
                    return new SessionInfo("盘中", day,
                        Math.min(5.0, ShanghaiTime.diffSeconds(day.withSecondsOfDay(LUNCH_SEC), now)));
                }
                if (clock < RESUME_SEC) {
                    return new SessionInfo("午休", day,
                        ShanghaiTime.diffSeconds(day.withSecondsOfDay(RESUME_SEC), now));
                }
                if (clock < CLOSE_SEC) {
                    return new SessionInfo("盘中", day,
                        Math.min(5.0, ShanghaiTime.diffSeconds(day.withSecondsOfDay(CLOSE_SEC), now)));
                }
                targetDay = day;
            } else {
                targetDay = MarketCalendar.adjacentTradingDay(day, -1);
            }
            ShanghaiTime nextOpen = MarketCalendar.adjacentTradingDay(day, 1).withSecondsOfDay(OPEN_SEC);
            return new SessionInfo("收盘", targetDay, ShanghaiTime.diffSeconds(nextOpen, now));
        }

        static final class ContractTerm {
            final String expiry;
            final boolean estimated;

            ContractTerm(String expiry, boolean estimated) {
                this.expiry = expiry;
                this.estimated = estimated;
            }
        }

        private static Map<String, ContractTerm> expectedContracts(ShanghaiTime day) {
            List<String> yms = new ArrayList<String>(4);
            List<ContractTerm> terms = new ArrayList<ContractTerm>(4);
            int n = day.year * 12 + day.month - 1;
            ShanghaiTime dayDate = day.dateOnly();
            while (yms.size() < 4) {
                int year = n / 12;
                int month = n % 12 + 1;
                DateTerm dt = MarketCalendar.indexDeliveryDate(year, month);
                if (dt.date.compareTo(dayDate) >= 0 && (yms.size() < 2 || month % 3 == 0)) {
                    yms.add(String.format(Locale.US, "%02d%02d", year % 100, month));
                    terms.add(new ContractTerm(dt.date.formatDate(), dt.estimated));
                }
                n++;
            }
            Map<String, ContractTerm> map = new LinkedHashMap<String, ContractTerm>();
            for (String prod : BasisCatalog.INDEX_SYMBOLS) {
                for (int i = 0; i < yms.size(); i++) {
                    map.put(prod + yms.get(i), terms.get(i));
                }
            }
            return map;
        }

        private static boolean isCompleteListing(Map<String, String> listed) {
            if (listed == null || listed.size() != 16) return false;
            int ih = 0, iff = 0, ic = 0, im = 0;
            for (String c : listed.keySet()) {
                if (c.startsWith("IH")) ih++;
                else if (c.startsWith("IF")) iff++;
                else if (c.startsWith("IC")) ic++;
                else if (c.startsWith("IM")) im++;
            }
            return ih == 4 && iff == 4 && ic == 4 && im == 4;
        }

        private Map<String, ContractTerm> resolveContracts(ShanghaiTime day) {
            String dayStr = day.formatDate();
            if (dayStr.equals(state.listingDay) && isCompleteListing(state.contracts)) {
                Map<String, ContractTerm> cached = new LinkedHashMap<String, ContractTerm>();
                for (Map.Entry<String, String> kv : state.contracts.entrySet()) {
                    cached.put(kv.getKey(), new ContractTerm(kv.getValue(), false));
                }
                return cached;
            }
            long tick = MonotonicClock.elapsedMs();
            if (dayStr.equals(listingAttemptDay) && tick - listingAttemptTick < 120000L) return expectedContracts(day);
            listingAttemptDay = dayStr;
            listingAttemptTick = tick;
            Map<String, String> listed = fetchCffexContracts(day);
            if (isCompleteListing(listed)) {
                state.listingDay = dayStr;
                state.contracts = listed;
                Map<String, ContractTerm> res = new LinkedHashMap<String, ContractTerm>();
                for (Map.Entry<String, String> kv : listed.entrySet()) {
                    res.put(kv.getKey(), new ContractTerm(kv.getValue(), false));
                }
                return res;
            }
            return expectedContracts(day);
        }

        private static Map<String, String> fetchCffexContracts(ShanghaiTime day) {
            Map<String, String> result = new LinkedHashMap<String, String>();
            try {
                String url = String.format(Locale.US,
                    "https://www.cffex.com.cn/sj/jycs/%04d%02d/%02d/index.xml", day.year, day.month, day.day);
                byte[] bytes = QuoteHttp.getBytes(url);
                // Exchange XML uses an ASCII-compatible encoding and needs no DTD.
                String markup = new String(bytes, StandardCharsets.ISO_8859_1);
                if (markup.indexOf(0) >= 0 || markup.contains("<!DOCTYPE")) return result;
                javax.xml.parsers.DocumentBuilder builder = DocumentBuilderFactory.newInstance().newDocumentBuilder();
                builder.setEntityResolver((publicId, systemId) -> {
                    throw new org.xml.sax.SAXException("不支持外部实体");
                });
                Document doc = builder.parse(new ByteArrayInputStream(bytes));
                String dayCompact = day.formatCompactDate();
                ShanghaiTime dayDate = day.dateOnly();
                NodeList nodes = doc.getElementsByTagName("INDEX");
                for (int i = 0; i < nodes.getLength(); i++) {
                    Element row = (Element) nodes.item(i);
                    String code = xmlText(row, "INSTRUMENT_ID");
                    String td = xmlText(row, "TRADING_DAY");
                    String ed = xmlText(row, "END_TRADING_DAY");
                    if (code == null || td == null || ed == null) continue;
                    if (!CONTRACT_REGEX.matcher(code).matches()) continue;
                    if (!dayCompact.equals(td)) continue;
                    ShanghaiTime expiry = ShanghaiTime.parseCompactDate(ed);
                    if (expiry != null && expiry.compareTo(dayDate) >= 0) {
                        result.put(code, expiry.formatDate());
                    }
                }
            } catch (Exception ignored) {
            }
            return result;
        }

        private static String xmlText(Element parent, String tag) {
            NodeList nl = parent.getElementsByTagName(tag);
            if (nl == null || nl.getLength() == 0) return null;
            String txt = nl.item(0).getTextContent();
            return txt != null ? txt.trim() : null;
        }

        private static Map<String, Quote> fetchTencent(String[] symbols) {
            Map<String, Quote> result = new LinkedHashMap<String, Quote>();
            if (symbols == null || symbols.length == 0) return result;
            try {
                String text = QuoteHttp.getGbk("https://qt.gtimg.cn/q=" + joinCsv(Arrays.asList(symbols)));
                Set<String> wanted = new HashSet<String>(Arrays.asList(symbols));
                Matcher m = TENCENT_REGEX.matcher(text);
                while (m.find()) {
                    String sym = m.group(1);
                    if (!wanted.contains(sym)) continue;
                    String[] f = m.group(2).split("~", -1);
                    if (f.length <= 30 || !f[2].equals(sym.substring(2))) continue;
                    ShanghaiTime stamp = ShanghaiTime.parseCompactTimestamp(f[30]);
                    if (stamp == null) continue;
                    Quote q = Quote.create(Formatting.parsePositive(f[3]), Formatting.parsePositive(f[4]), stamp, "腾讯");
                    if (q != null) result.put(sym, q);
                }
            } catch (Exception ignored) {
            }
            return result;
        }

        static Map<String, Quote> fetchSina(List<String> symbols) {
            Map<String, Quote> result = new LinkedHashMap<String, Quote>();
            if (symbols == null || symbols.isEmpty()) return result;
            try {
                List<String> names = new ArrayList<String>(symbols.size());
                for (String s : symbols) {
                    names.add(CONTRACT_REGEX.matcher(s).matches() ? ("nf_" + s) : s);
                }
                Set<String> wanted = new HashSet<String>(names);
                String text = QuoteHttp.getGb18030("https://hq.sinajs.cn/list=" + joinCsv(names));
                Matcher m = SINA_REGEX.matcher(text);
                while (m.find()) {
                    String name = m.group(1);
                    if (!wanted.contains(name)) continue;
                    String[] f = m.group(2).split(",", -1);
                    boolean future = name.startsWith("nf_");
                    int dayIdx = future ? 36 : 30;
                    int timeIdx = future ? 37 : 31;
                    // 股指期货用昨结算价 f[14]，现货指数用昨收价 f[2]
                    int prevIdx = future ? 14 : 2;
                    if (f.length <= Math.max(dayIdx, timeIdx)) continue;
                    ShanghaiTime stamp = ShanghaiTime.parseTimestamp(f[dayIdx] + " " + f[timeIdx]);
                    if (stamp == null) continue;
                    String key = future ? name.substring(3) : name;
                    Quote q = Quote.create(Formatting.parsePositive(f[3]), Formatting.parsePositive(f[prevIdx]), stamp, "新浪");
                    if (q != null) result.put(key, q);
                }
            } catch (Exception ignored) {
            }
            return result;
        }

        static Map<String, Quote> fetchEastMoneyCffex(List<String> codes) {
            return fetchEastMoneyCffex(codes, null);
        }

        @SuppressWarnings("unchecked")
        private static Map<String, Quote> fetchEastMoneyCffex(List<String> codes, ShanghaiTime closeStamp) {
            Map<String, Quote> result = new LinkedHashMap<String, Quote>();
            if (codes == null || codes.isEmpty()) return result;
            try {
                Set<String> wanted = new HashSet<String>(codes);
                Map<String, Object> data = QuoteHttp.getJsonObject(
                    "https://futsseapi.eastmoney.com/list/CFFEX?orderBy=dm&sort=asc&pageSize=120&pageIndex=0");
                if (data == null || !(data.get("list") instanceof List<?>)) return result;
                List<?> rows = (List<?>) data.get("list");
                for (Object item : rows) {
                    if (!(item instanceof Map<?, ?>)) continue;
                    Map<String, Object> row = (Map<String, Object>) item;
                    String code = row.get("dm") != null ? String.valueOf(row.get("dm")) : "";
                    String uid = row.get("uid") != null ? String.valueOf(row.get("uid")) : "";
                    if (!wanted.contains(code) || !uid.equals("CFFEX|" + code)) continue;
                    Quote q = eastMoneyIndexQuote(row, closeStamp);
                    if (q != null) result.put(code, q);
                }
            } catch (Exception ignored) {
            }
            return result;
        }

        static Quote eastMoneyIndexQuote(Map<String, Object> row, ShanghaiTime closeStamp) {
            Long updated = Formatting.asLong(row.get("utime"));
            if (updated == null) return null;
            ShanghaiTime stamp = ShanghaiTime.fromEpochSeconds(updated.longValue());
            Double price = Formatting.parsePositive(String.valueOf(row.get("p")));
            Double previous = Formatting.parsePositive(String.valueOf(row.get("zjsj")));
            if (closeStamp == null) return Quote.create(price, previous, stamp, "东方财富");
            Long close = Formatting.asLong(row.get("spsj"));
            Integer clock = ShanghaiTime.parseHhMmSsSeconds(String.valueOf(row.get("jysj")));
            Double closePrice = Formatting.parsePositive(String.valueOf(row.get("rp")));
            if (close == null || close.longValue() != closeStamp.toEpochSeconds() || !stamp.sameDate(closeStamp)
                || stamp.compareTo(closeStamp) < 0 || clock == null || clock.intValue() != stamp.secondsOfDay()
                || price == null || !price.equals(closePrice)) return null;
            return Quote.create(price, previous, closeStamp, "东方财富收盘快照");
        }

        @SuppressWarnings("unchecked")
        private static Quote fetchLunchIndex(String symbol, ShanghaiTime day) {
            try {
                Map<String, Object> root = QuoteHttp.getJsonObject(
                    "https://web.ifzq.gtimg.cn/appstock/app/minute/query?code=" + symbol);
                if (root == null) return null;
                Map<String, Object> data = (Map<String, Object>) root.get("data");
                if (data == null) return null;
                Map<String, Object> payload = (Map<String, Object>) data.get(symbol);
                if (payload == null) return null;
                Map<String, Object> series = (Map<String, Object>) payload.get("data");
                if (series == null) return null;
                String dayCompact = day.formatCompactDate();
                if (!dayCompact.equals(String.valueOf(series.get("date")))) return null;

                Double prev = null;
                if (payload.get("qt") instanceof Map<?, ?>) {
                    Map<String, Object> qt = (Map<String, Object>) payload.get("qt");
                    if (qt.get(symbol) instanceof List<?>) {
                        List<?> snap = (List<?>) qt.get(symbol);
                        if (snap.size() > 30 && symbol.substring(2).equals(String.valueOf(snap.get(2)))
                            && String.valueOf(snap.get(30)).startsWith(dayCompact)) {
                            prev = Formatting.parsePositive(String.valueOf(snap.get(4)));
                        }
                    }
                }
                Object recObj = series.get("data");
                if (!(recObj instanceof List<?>)) return null;
                List<?> records = (List<?>) recObj;
                for (int i = records.size() - 1; i >= 0; i--) {
                    String[] parts = String.valueOf(records.get(i)).trim().split("\\s+");
                    if (parts.length >= 2 && "1130".equals(parts[0])) {
                        return Quote.create(Formatting.parsePositive(parts[1]), prev, day.dateOnly().withSecondsOfDay(LUNCH_SEC), "腾讯午盘分时");
                    }
                }
            } catch (Exception ignored) {
            }
            return null;
        }

        @SuppressWarnings("unchecked")
        private static Quote fetchIndexClose(String symbol, ShanghaiTime day, ShanghaiTime previousDay, ShanghaiTime now) {
            try {
                String dayStr = day.formatDate();
                String prevStr = previousDay.formatDate();
                String url = String.format(Locale.US,
                    "https://web.ifzq.gtimg.cn/appstock/app/fqkline/get?param=%s,day,%s,%s,4,qfq",
                    symbol, prevStr, dayStr);
                Map<String, Object> root = QuoteHttp.getJsonObject(url);
                if (root == null) return null;
                Map<String, Object> data = (Map<String, Object>) root.get("data");
                if (data == null) return null;
                Map<String, Object> series = (Map<String, Object>) data.get(symbol);
                if (series == null) return null;
                Object barObj = series.containsKey("day") ? series.get("day") : series.get("qfqday");
                Map<String, Double> prices = new HashMap<String, Double>();
                if (barObj instanceof List<?>) {
                    for (Object rowObj : (List<?>) barObj) {
                        if (rowObj instanceof List<?>) {
                            List<?> r = (List<?>) rowObj;
                            if (r.size() >= 3) {
                                prices.put(String.valueOf(r.get(0)), Formatting.parsePositive(String.valueOf(r.get(2))));
                            }
                        }
                    }
                }
                Double close = prices.get(dayStr);
                Double prevClose = prices.get(prevStr);
                if (day.sameDate(now)) {
                    if (now.secondsOfDay() < CLOSE_CONFIRM_SEC) return null;
                    Map<String, Object> qt = series.get("qt") instanceof Map<?, ?> ? (Map<String, Object>) series.get("qt") : null;
                    List<?> tick = (qt != null && qt.get(symbol) instanceof List<?>) ? (List<?>) qt.get(symbol) : null;
                    if (tick == null || tick.size() <= 30 || !symbol.substring(2).equals(String.valueOf(tick.get(2)))) {
                        return null;
                    }
                    ShanghaiTime stamp = ShanghaiTime.parseCompactTimestamp(String.valueOf(tick.get(30)));
                    Double latest = Formatting.parsePositive(String.valueOf(tick.get(3)));
                    if (stamp == null || !stamp.sameDate(day) || stamp.secondsOfDay() < CLOSE_SEC
                        || close == null || latest == null || Math.abs(close.doubleValue() - latest.doubleValue()) > 0.011) {
                        return null;
                    }
                    if (prevClose == null) prevClose = Formatting.parsePositive(String.valueOf(tick.get(4)));
                }
                return Quote.create(close, prevClose, day.dateOnly().withSecondsOfDay(CLOSE_SEC), "腾讯日线");
            } catch (Exception ignored) {
                return null;
            }
        }

        static final class ClosePairVal {
            final Double close;
            final Double prevSettle;
            final String source;

            ClosePairVal(Double close, Double prevSettle) {
                this(close, prevSettle, "中金所日行情");
            }

            ClosePairVal(Double close, Double prevSettle, String source) {
                this.close = close;
                this.prevSettle = prevSettle;
                this.source = source;
            }
        }

        static Map<String, ClosePairVal> fetchCffexCloses(ShanghaiTime day) {
            Map<String, ClosePairVal> result = new LinkedHashMap<String, ClosePairVal>();
            try {
                String url = String.format(Locale.US,
                    "https://www.cffex.com.cn/sj/hqsj/rtj/%04d%02d/%02d/%04d%02d%02d_1.csv",
                    day.year, day.month, day.day, day.year, day.month, day.day);
                String text = QuoteHttp.getGb18030(url);
                String[] lines = text.split("\\r?\\n");
                if (lines.length < 2) return result;
                String[] headers = lines[0].split(",", -1);
                int codeIdx = -1, closeIdx = -1, prevSettleIdx = -1;
                for (int i = 0; i < headers.length; i++) {
                    String h = stripQuotes(headers[i]);
                    if ("合约代码".equals(h)) codeIdx = i;
                    else if ("今收盘".equals(h)) closeIdx = i;
                    else if ("前结算".equals(h)) prevSettleIdx = i;
                }
                if (codeIdx < 0 || closeIdx < 0) return result;
                for (int i = 1; i < lines.length; i++) {
                    if (lines[i].trim().isEmpty()) continue;
                    String[] cols = lines[i].split(",", -1);
                    if (cols.length <= Math.max(codeIdx, closeIdx)) continue;
                    String code = stripQuotes(cols[codeIdx]);
                    if (!CONTRACT_REGEX.matcher(code).matches()) continue;
                    Double close = Formatting.parsePositive(stripQuotes(cols[closeIdx]));
                    Double prevSettle = (prevSettleIdx >= 0 && cols.length > prevSettleIdx)
                        ? Formatting.parsePositive(stripQuotes(cols[prevSettleIdx])) : null;
                    result.put(code, new ClosePairVal(close, prevSettle));
                }
            } catch (Exception ignored) {
            }
            return result;
        }

        interface CffexCloseSupplier {
            Map<String, ClosePairVal> get(List<String> missing);
        }

        static Map<String, Quote> resolveCloseFutures(
            List<String> missingContracts,
            Map<String, Quote> sinaQuotes,
            CffexCloseSupplier fetchCffex,
            Map<String, SavedQuote> cachedRows,
            ShanghaiTime closeStamp
        ) {
            Map<String, Quote> futCloses = new LinkedHashMap<String, Quote>();
            Map<String, Quote> sinaPartial = new LinkedHashMap<String, Quote>();
            if (sinaQuotes != null) {
                for (Map.Entry<String, Quote> kv : sinaQuotes.entrySet()) {
                    Quote v = kv.getValue();
                    if (v != null && closeStamp.equals(v.stamp)) {
                        if (v.previous != null) {
                            Quote q = Quote.create(Double.valueOf(v.price), v.previous, closeStamp, "新浪收盘快照");
                            if (q != null) futCloses.put(kv.getKey(), q);
                        } else {
                            Quote pq = Quote.create(Double.valueOf(v.price), null, closeStamp, "新浪收盘快照");
                            if (pq != null) sinaPartial.put(kv.getKey(), pq);
                        }
                    }
                }
            }
            List<String> stillMissing = new ArrayList<String>();
            for (String c : missingContracts) {
                if (!futCloses.containsKey(c)) stillMissing.add(c);
            }
            if (!stillMissing.isEmpty() && fetchCffex != null) {
                Map<String, ClosePairVal> curCffex = fetchCffex.get(stillMissing);
                String closeIso = closeStamp.formatTimestamp();
                if (curCffex != null) {
                    for (String c : stillMissing) {
                        ClosePairVal row = curCffex.get(c);
                        if (row == null) continue;
                        if (row.close != null) {
                            Quote q = Quote.create(row.close, row.prevSettle, closeStamp, row.source);
                            if (q != null) futCloses.put(c, q);
                        } else if (row.prevSettle != null) {
                            if (sinaPartial.containsKey(c)) {
                                Quote q = Quote.create(Double.valueOf(sinaPartial.get(c).price), row.prevSettle, closeStamp, "新浪收盘快照");
                                if (q != null) futCloses.put(c, q);
                            } else if (cachedRows != null) {
                                SavedQuote cached = cachedRows.get(c);
                                if (cached != null && "收盘".equals(cached.kind) && closeIso.equals(cached.timeIso) && cached.price > 0.0) {
                                    String src = (cached.source == null || cached.source.isEmpty()) ? "新浪收盘快照" : cached.source;
                                    Quote q = Quote.create(Double.valueOf(cached.price), row.prevSettle, closeStamp, src);
                                    if (q != null) futCloses.put(c, q);
                                }
                            }
                        }
                    }
                }
            }
            for (Map.Entry<String, Quote> kv : sinaPartial.entrySet()) {
                if (!futCloses.containsKey(kv.getKey())) {
                    futCloses.put(kv.getKey(), kv.getValue());
                }
            }
            return futCloses;
        }

        private static boolean isFresh(Quote q, ShanghaiTime now, String mode, boolean future) {
            if (q == null || !q.stamp.sameDate(now)) return false;
            ShanghaiTime anchor = now;
            if ("午休".equals(mode)) {
                anchor = now.dateOnly().withSecondsOfDay(LUNCH_SEC);
                if (!future && q.stamp.secondsOfDay() < LUNCH_SEC) return false;
            }
            int start = anchor.secondsOfDay() >= RESUME_SEC ? RESUME_SEC : OPEN_SEC;
            double age = ShanghaiTime.diffSeconds(anchor, q.stamp);
            double late = (future && "午休".equals(mode)) ? 59.0 : 5.0;
            return q.stamp.secondsOfDay() >= start && age >= -late && age <= 180.0
                && ShanghaiTime.diffSeconds(q.stamp, now) <= 5L;
        }

        private static boolean isConfirmed(SavedQuote q, String mode, ShanghaiTime day) {
            if (q == null || q.timeIso == null || q.timeIso.isEmpty()) return false;
            String dayStr = day.formatDate();
            if (!mode.equals(q.kind) || !q.timeIso.startsWith(dayStr)) return false;
            if ("收盘".equals(mode)) return q.confirmedClose;
            if ("午休".equals(mode)) {
                if (q.spot != null) {
                    ShanghaiTime sp = q.spot.parsedTime();
                    return sp != null && sp.secondsOfDay() >= LUNCH_SEC;
                }
                ShanghaiTime qt = q.parsedTime();
                return qt != null && qt.secondsOfDay() >= LUNCH_SEC;
            }
            return true;
        }

        static boolean isCompleteSpot(SavedQuote q, String mode, ShanghaiTime day) {
            return isConfirmed(q, mode, day) && q.change != null && q.changePct != null;
        }

        static boolean isConfirmedRow(SavedQuote q, String mode, ShanghaiTime day) {
            return q != null
                && q.changeBasisVersion >= PREV_SETTLE_CHANGE_BASIS_VERSION
                && q.change != null
                && q.changePct != null
                && isConfirmed(q, mode, day);
        }

        static boolean remember(Map<String, SavedQuote> store, String key, SavedQuote value) {
            if (value == null) return false;
            SavedQuote old = store.get(key);
            if (old != null) {
                String oldIso = old.timeIso == null ? "" : old.timeIso;
                String valIso = value.timeIso == null ? "" : value.timeIso;
                String oldDay = oldIso.length() >= 10 ? oldIso.substring(0, 10) : "";
                String valDay = valIso.length() >= 10 ? valIso.substring(0, 10) : "";
                if (oldDay.length() == 10 && valDay.length() == 10 && valDay.compareTo(oldDay) < 0) {
                    return false;
                }
                boolean sameDay = (oldDay.length() == 10 && valDay.equals(oldDay));
                if (sameDay && "收盘".equals(old.kind) && !"收盘".equals(value.kind)) {
                    return false;
                }
                if (sameDay && "收盘".equals(old.kind) && old.confirmedClose
                    && old.changeBasisVersion >= PREV_SETTLE_CHANGE_BASIS_VERSION
                    && value.changeBasisVersion < old.changeBasisVersion) {
                    return false;
                }
                if (!(sameDay && "收盘".equals(value.kind))) {
                    boolean upgradingBasis = value.changeBasisVersion > old.changeBasisVersion;
                    if (value.spot != null && old.spot != null) {
                        String vSp = value.spot.timeIso == null ? "" : value.spot.timeIso;
                        String oSp = old.spot.timeIso == null ? "" : old.spot.timeIso;
                        if (vSp.compareTo(oSp) < 0) return false;
                    }
                    if (valIso.compareTo(oldIso) < 0) {
                        ShanghaiTime oldDt = old.parsedTime();
                        ShanghaiTime valDt = value.parsedTime();
                        double deltaSec = (oldDt != null && valDt != null) ? ShanghaiTime.diffSeconds(oldDt, valDt) : -1.0;
                        boolean allowLunchUpgrade = upgradingBasis
                            && sameDay
                            && "午休".equals(old.kind)
                            && "午休".equals(value.kind)
                            && oldDt != null
                            && valDt != null
                            && valDt.secondsOfDay() >= LUNCH_UPGRADE_MIN_SEC
                            && deltaSec >= 0.0
                            && deltaSec <= 60.0;
                        if (!allowLunchUpgrade) return false;

                        Double prevSettle = null;
                        if (value.previous != null && !Double.isNaN(value.previous.doubleValue())
                            && !Double.isInfinite(value.previous.doubleValue()) && value.previous.doubleValue() > 0.0) {
                            prevSettle = value.previous;
                        } else if (value.change != null && !Double.isNaN(value.change.doubleValue())
                            && !Double.isInfinite(value.change.doubleValue())) {
                            double derived = value.price - value.change.doubleValue();
                            if (!Double.isNaN(derived) && !Double.isInfinite(derived) && derived > 0.0) {
                                prevSettle = Double.valueOf(Formatting.roundAwayFromZero(derived, 4));
                            }
                        }
                        if (prevSettle == null) return false;

                        double chg = old.price - prevSettle.doubleValue();
                        double pct = chg / prevSettle.doubleValue() * 100.0;
                        SavedQuote upgraded = new SavedQuote();
                        upgraded.price = old.price;
                        upgraded.previous = Double.valueOf(Formatting.roundAwayFromZero(prevSettle.doubleValue(), 4));
                        upgraded.change = Double.valueOf(Formatting.roundAwayFromZero(chg, 2));
                        upgraded.changePct = Double.valueOf(Formatting.roundAwayFromZero(pct, 2));
                        upgraded.timeIso = old.timeIso;
                        upgraded.source = old.source;
                        upgraded.kind = old.kind;
                        upgraded.confirmedClose = old.confirmedClose;
                        upgraded.changeBasisVersion = value.changeBasisVersion;
                        upgraded.sessionIso = old.sessionIso;
                        upgraded.tradeDate = old.tradeDate;
                        upgraded.dayClose = old.dayClose;
                        upgraded.spot = old.spot;
                        store.put(key, upgraded);
                        return true;
                    }
                }
            }
            store.put(key, value);
            return true;
        }

        private static List<String> normalizeActiveProducts(List<String> activeProducts) {
            List<String> res = new ArrayList<String>();
            if (activeProducts == null || activeProducts.isEmpty()) return res;
            Set<String> picked = new HashSet<String>();
            for (String s : activeProducts) {
                if (s != null && !s.trim().isEmpty()) {
                    picked.add(s.trim().toUpperCase(Locale.US));
                }
            }
            for (String idx : BasisCatalog.INDEX_SYMBOLS) {
                if (picked.contains(idx)) res.add(idx);
            }
            return res;
        }

        public BasisSnapshotView snapshot(boolean manual) {
            return snapshot(manual, Arrays.asList(BasisCatalog.INDEX_SYMBOLS));
        }

        public BasisSnapshotView snapshot(boolean manual, List<String> activeProducts) {
            synchronized (lock) {
                int curVer = viewVersion.get();
                if (curVer != appliedViewVersion) {
                    appliedViewVersion = curVer;
                    lastView = null;
                    lastKey = "";
                    lastFetchTick = -999999L;
                }

                ShanghaiTime now = MarketCalendar.nowShanghai();
                SessionInfo sess = computeSession(now);
                List<String> products = normalizeActiveProducts(activeProducts);
                if (products.isEmpty()) {
                    lastKey = "";
                    lastView = null;
                    BasisSnapshotView empty = new BasisSnapshotView();
                    empty.tradeDate = sess.targetDay.formatDate();
                    empty.mode = sess.mode;
                    empty.isLive = false;
                    empty.hasError = false;
                    empty.nextRefreshMs = 60000;
                    return empty;
                }

                ensureLoaded();
                boolean waitingClose = "收盘".equals(sess.mode) && sess.targetDay.sameDate(now) && now.secondsOfDay() < CLOSE_CONFIRM_SEC;
                boolean waitingLunch = "午休".equals(sess.mode) && sess.targetDay.sameDate(now) && now.secondsOfDay() < LUNCH_CONFIRM_SEC;
                String key = sess.mode + "|" + sess.targetDay.formatDate() + "|"
                    + (now.secondsOfDay() >= RESUME_SEC) + "|" + waitingClose + "|" + waitingLunch + "|" + joinCsv(products);
                if (!key.equals(lastKey)) lunchAttempts = 0;

                long nowTick = MonotonicClock.elapsedMs();
                int minIntervalMs = (manual || "盘中".equals(sess.mode)) ? 4500 : 115000;
                boolean due = (nowTick - lastFetchTick) >= minIntervalMs || lastView == null;
                if (!key.equals(lastKey) || (due && (!"午休".equals(sess.mode) || manual || lunchAttempts < 3))) {
                    lastFetchTick = nowTick;
                    lastView = build(now, sess.mode, sess.targetDay, products);
                    lastKey = key;
                    saveState();
                }

                ShanghaiTime afterNow = MarketCalendar.nowShanghai();
                SessionInfo afterSess = computeSession(afterNow);
                double endWait = afterSess.waitSec;
                if (!afterSess.mode.equals(sess.mode) || !afterSess.targetDay.sameDate(sess.targetDay)) {
                    endWait = 0.5;
                } else if ("盘中".equals(sess.mode)) {
                    endWait = Math.min(endWait, 5.0);
                } else if (waitingLunch) {
                    endWait = Math.max(0.5, ShanghaiTime.diffSeconds(sess.targetDay.withSecondsOfDay(LUNCH_CONFIRM_SEC), afterNow));
                } else if ("午休".equals(sess.mode) && lunchAttempts < 3 && lastView.hasError) {
                    endWait = Math.min(endWait, 60.0);
                } else if (waitingClose) {
                    endWait = Math.max(0.5, ShanghaiTime.diffSeconds(sess.targetDay.withSecondsOfDay(CLOSE_CONFIRM_SEC), afterNow));
                } else if ("收盘".equals(sess.mode) && lastView.hasError) {
                    endWait = Math.min(endWait, 120.0);
                }
                lastView.nextRefreshMs = Math.max(500, (int) Math.round(endWait * 1000.0));
                return lastView;
            }
        }

        private BasisSnapshotView build(final ShanghaiTime now, String mode, final ShanghaiTime day, List<String> products) {
            Map<String, ContractTerm> allContracts = resolveContracts(day);
            Set<String> activeSet = new HashSet<String>(products);
            Map<String, ContractTerm> contracts = new LinkedHashMap<String, ContractTerm>();
            for (Map.Entry<String, ContractTerm> kv : allContracts.entrySet()) {
                if (kv.getKey().length() >= 2 && activeSet.contains(kv.getKey().substring(0, 2))) {
                    contracts.put(kv.getKey(), kv.getValue());
                }
            }

            final List<String> missingContracts = new ArrayList<String>();
            for (String c : contracts.keySet()) {
                SavedQuote existing = state.rows.get(c);
                if (!isConfirmedRow(existing, mode, day)) missingContracts.add(c);
            }
            List<String> missingSpotProds = new ArrayList<String>();
            for (String p : products) {
                SavedQuote existing = state.spots.get(p);
                if (!isCompleteSpot(existing, mode, day)) missingSpotProds.add(p);
            }

            Map<String, Quote> freshSpots = new LinkedHashMap<String, Quote>();
            Map<String, SavedQuote> freshPairSpots = new LinkedHashMap<String, SavedQuote>();
            Map<String, Quote> freshPairFuts = new LinkedHashMap<String, Quote>();

            if ("收盘".equals(mode)) {
                if ((!missingContracts.isEmpty() || !missingSpotProds.isEmpty())
                    && (day.dateOnly().compareTo(now.dateOnly()) < 0 || now.secondsOfDay() >= CLOSE_CONFIRM_SEC)) {
                    final ShanghaiTime prevDay = MarketCalendar.adjacentTradingDay(day, -1);
                    ShanghaiTime closeStamp = day.dateOnly().withSecondsOfDay(CLOSE_SEC);

                    Future<Map<String, Quote>> sinaFut = !missingContracts.isEmpty()
                        ? QUOTE_POOL.submit(new Callable<Map<String, Quote>>() {
                            @Override
                            public Map<String, Quote> call() {
                                return fetchSina(missingContracts);
                            }
                        })
                        : null;
                    Map<String, Future<Quote>> spotFuts = new LinkedHashMap<String, Future<Quote>>();
                    for (final String prod : missingSpotProds) {
                        final String sym = PRODUCT_SPOT_SYMBOLS.get(prod);
                        spotFuts.put(prod, QUOTE_POOL.submit(new Callable<Quote>() {
                            @Override
                            public Quote call() {
                                return fetchIndexClose(sym, day, prevDay, now);
                            }
                        }));
                    }
                    Map<String, Quote> sinaRes = awaitOrEmpty(sinaFut);
                    for (Map.Entry<String, Future<Quote>> kv : spotFuts.entrySet()) {
                        Quote sq = awaitOrNull(kv.getValue());
                        if (sq != null) freshSpots.put(kv.getKey(), sq);
                    }

                    Map<String, Quote> futCloses = resolveCloseFutures(
                        missingContracts,
                        sinaRes,
                        new CffexCloseSupplier() {
                            @Override
                            public Map<String, ClosePairVal> get(List<String> missing) {
                                Map<String, ClosePairVal> official = fetchCffexCloses(day);
                                List<String> incomplete = new ArrayList<String>();
                                for (String code : missing) {
                                    ClosePairVal row = official.get(code);
                                    if (row == null || row.close == null || row.prevSettle == null) incomplete.add(code);
                                }
                                for (Map.Entry<String, Quote> kv : fetchEastMoneyCffex(incomplete, closeStamp).entrySet()) {
                                    Quote backup = kv.getValue();
                                    ClosePairVal row = official.get(kv.getKey());
                                    boolean officialClose = row != null && row.close != null;
                                    official.put(kv.getKey(), new ClosePairVal(officialClose ? row.close : Double.valueOf(backup.price),
                                        row != null && row.prevSettle != null ? row.prevSettle : backup.previous,
                                        officialClose ? row.source : backup.source));
                                }
                                return official;
                            }
                        },
                        state.rows,
                        closeStamp
                    );
                    for (String c : missingContracts) {
                        Quote fq = futCloses.get(c);
                        if (fq == null) continue;
                        String p = c.substring(0, 2);
                        SavedQuote spotSaved = null;
                        if (freshSpots.containsKey(p)) {
                            spotSaved = SavedQuote.fromQuote(freshSpots.get(p), mode, true);
                        } else if (state.spots.containsKey(p) && isConfirmed(state.spots.get(p), mode, day)) {
                            spotSaved = state.spots.get(p);
                        }
                        if (spotSaved != null) {
                            freshPairSpots.put(c, spotSaved);
                            freshPairFuts.put(c, fq);
                        }
                    }
                }
            } else if ("盘中".equals(mode) || ((!missingContracts.isEmpty() || !missingSpotProds.isEmpty())
                && (!"午休".equals(mode) || now.secondsOfDay() >= LUNCH_CONFIRM_SEC))) {
                if ("午休".equals(mode)) lunchAttempts++;
                final String[] spotSyms = new String[products.size()];
                for (int i = 0; i < products.size(); i++) {
                    spotSyms[i] = PRODUCT_SPOT_SYMBOLS.get(products.get(i));
                }
                final List<String> sinaList = new ArrayList<String>(Arrays.asList(spotSyms));
                sinaList.addAll(contracts.keySet());

                Future<Map<String, Quote>> tcFut = QUOTE_POOL.submit(new Callable<Map<String, Quote>>() {
                    @Override
                    public Map<String, Quote> call() {
                        return fetchTencent(spotSyms);
                    }
                });
                Future<Map<String, Quote>> snFut = QUOTE_POOL.submit(new Callable<Map<String, Quote>>() {
                    @Override
                    public Map<String, Quote> call() {
                        return fetchSina(sinaList);
                    }
                });
                Map<String, Future<Quote>> lunchFuts = new LinkedHashMap<String, Future<Quote>>();
                if ("午休".equals(mode)) {
                    for (final String prod : products) {
                        final String sym = PRODUCT_SPOT_SYMBOLS.get(prod);
                        lunchFuts.put(prod, QUOTE_POOL.submit(new Callable<Quote>() {
                            @Override
                            public Quote call() {
                                return fetchLunchIndex(sym, now.dateOnly());
                            }
                        }));
                    }
                }

                Map<String, Quote> tc = awaitOrEmpty(tcFut);
                Map<String, Quote> sn = awaitOrEmpty(snFut);
                Map<String, Quote> lunchRes = new LinkedHashMap<String, Quote>();
                for (Map.Entry<String, Future<Quote>> kv : lunchFuts.entrySet()) {
                    lunchRes.put(kv.getKey(), awaitOrNull(kv.getValue()));
                }
                ShanghaiTime checkNow = MarketCalendar.nowShanghai();

                Map<String, List<Quote>> spotCandidates = new LinkedHashMap<String, List<Quote>>();
                for (String p : products) {
                    String sym = PRODUCT_SPOT_SYMBOLS.get(p);
                    List<Quote> cands = new ArrayList<Quote>(3);
                    if ("午休".equals(mode) && isFresh(lunchRes.get(p), checkNow, mode, false)) {
                        cands.add(lunchRes.get(p));
                    }
                    if (isFresh(tc.get(sym), checkNow, mode, false)) cands.add(tc.get(sym));
                    if (isFresh(sn.get(sym), checkNow, mode, false)) cands.add(sn.get(sym));
                    spotCandidates.put(p, cands);
                    if (!cands.isEmpty()) freshSpots.put(p, cands.get(0));
                }

                List<String> missingFut = new ArrayList<String>();
                for (String c : contracts.keySet()) {
                    String p = c.substring(0, 2);
                    Quote fq = sn.get(c);
                    Quote matchedSpot = matchSpot(spotCandidates.get(p), fq, checkNow, mode);
                    if (matchedSpot != null) {
                        freshPairSpots.put(c, SavedQuote.fromQuote(matchedSpot, mode, false));
                        freshPairFuts.put(c, fq);
                    } else if (!spotCandidates.get(p).isEmpty()) {
                        missingFut.add(c);
                    }
                }
                if (!missingFut.isEmpty()) {
                    Map<String, Quote> em = fetchEastMoneyCffex(missingFut);
                    ShanghaiTime emCheckNow = MarketCalendar.nowShanghai();
                    for (String c : missingFut) {
                        String p = c.substring(0, 2);
                        Quote fq = em.get(c);
                        List<Quote> validSpots = new ArrayList<Quote>();
                        for (Quote sq : spotCandidates.get(p)) {
                            if (isFresh(sq, emCheckNow, mode, false)) validSpots.add(sq);
                        }
                        Quote matchedSpot = matchSpot(validSpots, fq, emCheckNow, mode);
                        if (matchedSpot != null) {
                            freshPairSpots.put(c, SavedQuote.fromQuote(matchedSpot, mode, false));
                            freshPairFuts.put(c, fq);
                        }
                    }
                }
            }

            BasisSnapshotView view = new BasisSnapshotView();
            view.tradeDate = day.formatDate();
            view.mode = mode;
            view.isLive = "盘中".equals(mode);

            for (String product : products) {
                boolean spotAccepted = false;
                if (freshSpots.containsKey(product)) {
                    spotAccepted = remember(state.spots, product, SavedQuote.fromQuote(freshSpots.get(product), mode, "收盘".equals(mode)));
                }
                SavedQuote spotSaved = state.spots.get(product);
                TableGroup group = new TableGroup();
                group.name = PRODUCT_DISPLAY_NAMES.get(product);
                group.code = product;
                applyHeaderDisplay(group, spotSaved, spotAccepted, mode, day);
                if (group.statusWarn) view.hasError = true;

                List<String> sortedCodes = new ArrayList<String>();
                for (String c : contracts.keySet()) {
                    if (c.startsWith(product)) sortedCodes.add(c);
                }
                Collections.sort(sortedCodes);
                for (int rIdx = 0; rIdx < sortedCodes.size(); rIdx++) {
                    String code = sortedCodes.get(rIdx);
                    ContractTerm term = contracts.get(code);
                    boolean accepted = false;
                    if (freshPairFuts.containsKey(code)) {
                        Quote fq = freshPairFuts.get(code);
                        boolean hasPrevSettleChange = fq != null && fq.change != null && fq.changePct != null;
                        SavedQuote cand = SavedQuote.fromQuote(fq, mode, "收盘".equals(mode) && hasPrevSettleChange);
                        cand.changeBasisVersion = (cand.change != null && cand.changePct != null) ? PREV_SETTLE_CHANGE_BASIS_VERSION : 0;
                        cand.spot = freshPairSpots.get(code);
                        accepted = remember(state.rows, code, cand);
                    }
                    SavedQuote rowSaved = state.rows.get(code);
                    TableRowItem item = buildIndexRow(code, rIdx == 0, term.expiry, term.estimated, rowSaved, accepted, mode, day);
                    if (item.showWarnDot) view.hasError = true;
                    group.rows.add(item);
                }
                view.groups.add(group);
            }
            return view;
        }

        private static Quote matchSpot(List<Quote> spots, Quote future, ShanghaiTime now, String mode) {
            if (future == null || spots == null || !isFresh(future, now, mode, true)) return null;
            for (Quote sq : spots) {
                if (Math.abs(ShanghaiTime.diffSeconds(sq.stamp, future.stamp)) <= 60L) {
                    return sq;
                }
            }
            return null;
        }

        private static void applyHeaderDisplay(TableGroup group, SavedQuote q, boolean current, String mode, ShanghaiTime day) {
            if (q == null) {
                group.priceText = "—";
                group.changePctText = "—";
                group.statusOrTimeText = "收盘".equals(mode) ? "待收盘" : "暂无报价";
                group.statusWarn = true;
                group.toolTipText = group.statusOrTimeText;
                return;
            }
            boolean valid = ("收盘".equals(mode) || "午休".equals(mode)) && isCompleteSpot(q, mode, day);
            boolean stale = !(valid || current) || q.changePct == null;
            boolean pendingClose = "收盘".equals(mode) && !valid;

            group.priceText = Formatting.formatNumber(Double.valueOf(q.price), 2, false, "");
            group.changePctText = Formatting.formatNumber(q.changePct, 2, true, "%");
            group.changePctValue = q.changePct;

            if (stale && pendingClose) { group.statusOrTimeText = "上次有效·待收盘"; group.statusWarn = true; }
            else if (stale) { group.statusOrTimeText = "上次有效"; group.statusWarn = true; }
            else if (pendingClose) { group.statusOrTimeText = "待收盘"; group.statusWarn = true; }
            else {
                group.statusOrTimeText = (q.timeIso != null && q.timeIso.length() >= 19) ? q.timeIso.substring(11, 19) : q.timeIso;
                group.statusWarn = false;
            }
            group.toolTipText = "涨跌额 " + Formatting.formatNumber(q.change, 2, true, "") + "\n" + q.source + " · " + q.timeIso;
        }

        static TableRowItem buildIndexRow(
            String code,
            boolean isNear,
            String expiryStr,
            boolean estimated,
            SavedQuote q,
            boolean current,
            String mode,
            ShanghaiTime day
        ) {
            TableRowItem item = new TableRowItem();
            item.code = code;
            item.highlightCode = isNear;
            item.daysToolTip = "交割日 " + expiryStr;
            item.annualToolTip = estimated ? "交易日历尚未覆盖交割日，剩余天数及年化贴水为预估" : "年化贴水";

            if (q == null) {
                item.priceText = "—";
                item.changePctText = "—";
                item.daysText = "—";
                item.basisText = "—";
                item.annualText = "—";
                item.showWarnDot = true;
                item.toolTipText = "收盘".equals(mode) ? "暂无有效报价 · 待收盘" : "暂无有效报价";
                return item;
            }

            boolean hasPrevSettle = q.changeBasisVersion >= PREV_SETTLE_CHANGE_BASIS_VERSION;
            Double displayChange = hasPrevSettle ? q.change : null;
            Double displayChangePct = hasPrevSettle ? q.changePct : null;

            boolean valid = ("收盘".equals(mode) || "午休".equals(mode)) && isConfirmedRow(q, mode, day);
            boolean stale = !(valid || current) || !hasPrevSettle;
            boolean pendingClose = "收盘".equals(mode) && !valid;

            ShanghaiTime qTime = q.parsedTime();
            ShanghaiTime expiryDt = ShanghaiTime.parseDate(expiryStr);
            int days = (qTime != null && expiryDt != null) ? ShanghaiTime.daysBetween(qTime, expiryDt) : 0;
            Double basis = q.spot != null ? Double.valueOf(q.spot.price - q.price) : null;
            Double annual = (basis != null && q.spot != null && q.spot.price > 0.0 && days > 0)
                ? Double.valueOf(basis.doubleValue() / q.spot.price * 36500.0 / days) : null;

            item.priceText = Formatting.formatNumber(Double.valueOf(q.price), 2, false, "");
            item.changePctText = Formatting.formatNumber(displayChangePct, 2, true, "%");
            item.changePctValue = displayChangePct;
            item.daysText = Integer.toString(days);
            item.basisText = Formatting.formatNumber(basis, 2, true, "");
            item.annualText = Formatting.formatNumber(annual, 2, true, "%");
            item.nearDelivery = (days <= 5 && days > 0);
            item.showWarnDot = stale || pendingClose;

            List<String> tips = new ArrayList<String>();
            if (stale && pendingClose) tips.add("上次有效 · 待收盘");
            else if (stale) tips.add("上次有效");
            else if (pendingClose) tips.add("待收盘");
            tips.add("涨跌额 " + Formatting.formatNumber(displayChange, 2, true, ""));
            tips.add("交割日 " + expiryStr + (estimated ? "（预估）" : ""));
            tips.add(q.source + " · " + q.timeIso);
            if (q.spot != null) {
                tips.add("配对现货 " + Formatting.formatNumber(Double.valueOf(q.spot.price), 2, false, "")
                    + " · " + q.spot.source + " · " + q.spot.timeIso);
            }
            item.toolTipText = joinLines(tips);
            return item;
        }
    }

    public static final class DceCommoditySpec {
        public final String symbol;
        public final String displayName;
        public final String sinaNamePrefix;
        public final int expectedListedCount;
        public final int priceDigits;
        public final int changeDigits;
        public final String cacheFileName;

        public DceCommoditySpec(String symbol, String displayName, String sinaNamePrefix,
                                int expectedListedCount, int priceDigits, int changeDigits, String cacheFileName) {
            this.symbol = symbol;
            this.displayName = displayName;
            this.sinaNamePrefix = sinaNamePrefix;
            this.expectedListedCount = expectedListedCount;
            this.priceDigits = priceDigits;
            this.changeDigits = changeDigits;
            this.cacheFileName = cacheFileName;
        }

        public static final DceCommoditySpec IRON = new DceCommoditySpec(
            "I", "铁矿石", "铁矿石", 12, 1, 2, "iron_basis_native.json"
        );
        public static final DceCommoditySpec MEAL = new DceCommoditySpec(
            "M", "豆粕", "豆粕", 8, 0, 0, "meal_basis_native.json"
        );
    }

    public static final class DceSnapshotResult {
        public TableGroup group;
        public String tradeDate;
        public String mode;
        public int nextRefreshMs;
        public boolean isLive;
        public boolean hasError;
    }

    public static final class DceBasisEngine {
        private static final int[][] DAY_SESSIONS_SEC = new int[][] {
            { 9 * 3600, 10 * 3600 + 15 * 60 },
            { 10 * 3600 + 30 * 60, 11 * 3600 + 30 * 60 },
            { 13 * 3600 + 30 * 60, 15 * 3600 }
        };
        private static final int NIGHT_OPEN_SEC = 21 * 3600;
        private static final int NIGHT_CLOSE_SEC = 23 * 3600;

        static final class DceSession {
            String mode;
            ShanghaiTime tradeDay;
            ShanghaiTime contractDay;
            ShanghaiTime start; // null when recessed/closed
            ShanghaiTime end;
        }

        private final DceCommoditySpec spec;
        private final Pattern sinaRegex;
        private final Pattern codeRegex;
        private final Object lock = new Object();
        private final File cacheFile;
        private DceCacheState state;
        private long lastFetchTick = -999999L;
        private long lastCloseRetryTick = -999999L;
        private long lastListCheckTick = -999999L;
        private String activeSessionKey = "";
        private String finalizedRecessKey = "";
        private final Set<String> currentPairs = new HashSet<String>();
        private String currentBase = null;
        private final AtomicInteger viewVersion = new AtomicInteger(0);
        private int appliedViewVersion = 0;

        public DceBasisEngine(DceCommoditySpec spec, File cacheFile) {
            this.spec = spec;
            this.cacheFile = cacheFile;
            String symEsc = Pattern.quote(spec.symbol);
            this.sinaRegex = Pattern.compile("hq_str_nf_(" + symEsc + "\\d{4})=\"([^\"]*)\"");
            this.codeRegex = Pattern.compile("^" + symEsc + "\\d{2}(0[1-9]|1[012])$");
        }

        public void invalidateView() {
            viewVersion.incrementAndGet();
        }

        void ensureLoaded() {
            if (state != null) return;
            try {
                if (cacheFile != null && cacheFile.exists()) {
                    state = DceCacheState.fromMap(MiniJson.parseObject(FileUtil.readUtf8(cacheFile)));
                }
            } catch (Exception ignored) {
                state = null;
            }
            if (state == null) state = new DceCacheState();
        }

        private void saveState() {
            if (cacheFile == null || state == null) return;
            FileUtil.writeUtf8Atomic(cacheFile, MiniJson.stringify(state.toMap()));
        }

        static DceSession computeSession(ShanghaiTime now) {
            ShanghaiTime day = now.dateOnly();
            ShanghaiTime following = MarketCalendar.adjacentTradingDay(day, 1);
            if (MarketCalendar.isTradingDay(day)) {
                String[] beforeModes = new String[] { "收盘", "盘中休市", "午间休市" };
                for (int i = 0; i < DAY_SESSIONS_SEC.length; i++) {
                    ShanghaiTime segStart = day.withSecondsOfDay(DAY_SESSIONS_SEC[i][0]);
                    ShanghaiTime segEnd = day.withSecondsOfDay(DAY_SESSIONS_SEC[i][1]);
                    if (now.compareTo(segStart) < 0) {
                        ShanghaiTime prev = MarketCalendar.adjacentTradingDay(day, -1);
                        DceSession s = new DceSession();
                        if ("收盘".equals(beforeModes[i]) && MarketCalendar.nightEnabled(prev)) {
                            s.mode = "夜盘休市";
                            s.tradeDay = day;
                            s.contractDay = day;
                        } else {
                            s.mode = beforeModes[i];
                            s.tradeDay = "收盘".equals(beforeModes[i]) ? prev : day;
                            s.contractDay = day;
                        }
                        s.start = null;
                        s.end = segStart;
                        return s;
                    }
                    if (now.compareTo(segEnd) < 0) {
                        DceSession s = new DceSession();
                        s.mode = "日盘";
                        s.tradeDay = day;
                        s.contractDay = day;
                        s.start = segStart;
                        s.end = segEnd;
                        return s;
                    }
                }
                if (MarketCalendar.nightEnabled(day)) {
                    ShanghaiTime nOpen = day.withSecondsOfDay(NIGHT_OPEN_SEC);
                    ShanghaiTime nClose = day.withSecondsOfDay(NIGHT_CLOSE_SEC);
                    DceSession s = new DceSession();
                    if (now.compareTo(nOpen) < 0) {
                        s.mode = "日盘收盘";
                        s.tradeDay = day;
                        s.contractDay = following;
                        s.start = null;
                        s.end = nOpen;
                    } else if (now.compareTo(nClose) < 0) {
                        s.mode = "夜盘";
                        s.tradeDay = following;
                        s.contractDay = following;
                        s.start = nOpen;
                        s.end = nClose;
                    } else {
                        s.mode = "夜盘休市";
                        s.tradeDay = following;
                        s.contractDay = following;
                        s.start = null;
                        s.end = following.withSecondsOfDay(DAY_SESSIONS_SEC[0][0]);
                    }
                    return s;
                }
                DceSession s = new DceSession();
                s.mode = "日盘收盘";
                s.tradeDay = day;
                s.contractDay = following;
                s.start = null;
                s.end = following.withSecondsOfDay(DAY_SESSIONS_SEC[0][0]);
                return s;
            }
            ShanghaiTime prevDay = MarketCalendar.adjacentTradingDay(day, -1);
            DceSession s = new DceSession();
            if (MarketCalendar.nightEnabled(prevDay)) {
                s.mode = "夜盘休市";
                s.tradeDay = following;
                s.contractDay = following;
            } else {
                s.mode = "休市";
                s.tradeDay = prevDay;
                s.contractDay = following;
            }
            s.start = null;
            s.end = following.withSecondsOfDay(DAY_SESSIONS_SEC[0][0]);
            return s;
        }

        private static ShanghaiTime[] lastSessionWindow(DceSession s) {
            if ("夜盘休市".equals(s.mode)) {
                ShanghaiTime night = MarketCalendar.adjacentTradingDay(s.tradeDay, -1);
                return new ShanghaiTime[] { night.withSecondsOfDay(NIGHT_OPEN_SEC), night.withSecondsOfDay(NIGHT_CLOSE_SEC) };
            }
            int idx = 2;
            if ("盘中休市".equals(s.mode)) idx = 0;
            else if ("午间休市".equals(s.mode)) idx = 1;
            return new ShanghaiTime[] {
                s.tradeDay.withSecondsOfDay(DAY_SESSIONS_SEC[idx][0]),
                s.tradeDay.withSecondsOfDay(DAY_SESSIONS_SEC[idx][1])
            };
        }

        private Map<String, Quote> fetchSinaDce(List<String> codes, DceSession sess) {
            Map<String, Quote> result = new LinkedHashMap<String, Quote>();
            if (codes == null || codes.isEmpty()) return result;
            try {
                List<String> reqNames = new ArrayList<String>(codes.size());
                for (String c : codes) reqNames.add("nf_" + c);
                Set<String> wanted = new HashSet<String>(codes);
                String text = QuoteHttp.getGb18030("https://hq.sinajs.cn/list=" + joinCsv(reqNames));
                Matcher m = sinaRegex.matcher(text);
                while (m.find()) {
                    String code = m.group(1);
                    if (!wanted.contains(code)) continue;
                    String[] f = m.group(2).split(",", -1);
                    if (f.length < 18 || !f[0].equals(spec.sinaNamePrefix + code.substring(spec.symbol.length()))) {
                        continue;
                    }
                    ShanghaiTime d = ShanghaiTime.parseDate(f[17]);
                    Integer sec = ShanghaiTime.parseHhMmSsSeconds(f[1]);
                    if (d == null || sec == null) continue;
                    int clock = sec.intValue();
                    if ("夜盘".equals(sess.mode) && d.sameDate(sess.tradeDay)
                        && clock >= NIGHT_OPEN_SEC && clock <= NIGHT_CLOSE_SEC && sess.start != null) {
                        d = sess.start.dateOnly();
                    }
                    Quote q = Quote.create(Formatting.parsePositive(f[8]), Formatting.parsePositive(f[10]),
                        d.withSecondsOfDay(clock), "新浪");
                    if (q != null) result.put(code, q);
                }
            } catch (Exception ignored) {
            }
            return result;
        }

        private static final class EmListingResult {
            final Map<String, Quote> listing;
            final boolean complete;

            EmListingResult(Map<String, Quote> listing, boolean complete) {
                this.listing = listing;
                this.complete = complete;
            }
        }

        @SuppressWarnings("unchecked")
        private EmListingResult fetchEastMoneyDce() {
            Map<String, Quote> listing = new LinkedHashMap<String, Quote>();
            boolean complete = false;
            try {
                Map<String, Object> data = QuoteHttp.getJsonObject(
                    "https://futsseapi.eastmoney.com/list/DCE?orderBy=dm&sort=asc&pageSize=500&pageIndex=0");
                if (data == null || !(data.get("list") instanceof List<?>)) {
                    return new EmListingResult(listing, false);
                }
                List<?> rows = (List<?>) data.get("list");
                for (Object item : rows) {
                    if (!(item instanceof Map<?, ?>)) continue;
                    Map<String, Object> row = (Map<String, Object>) item;
                    String code = row.get("dm") != null ? String.valueOf(row.get("dm")).toUpperCase(Locale.US) : "";
                    String uid = row.get("uid") != null ? String.valueOf(row.get("uid")) : "";
                    if (!codeRegex.matcher(code).matches() || !uid.equals("DCE|" + code.toLowerCase(Locale.US))) {
                        continue;
                    }
                    Long utime = Formatting.asLong(row.get("utime"));
                    if (utime == null) {
                        listing.put(code, null);
                        continue;
                    }
                    ShanghaiTime stamp = ShanghaiTime.fromEpochSeconds(utime.longValue());
                    Integer jysjSec = row.get("jysj") != null ? ShanghaiTime.parseHhMmSsSeconds(String.valueOf(row.get("jysj"))) : null;
                    if (jysjSec == null || stamp.secondsOfDay() != jysjSec.intValue()) {
                        listing.put(code, null);
                        continue;
                    }
                    Double p = row.get("p") != null ? Formatting.parsePositive(String.valueOf(row.get("p"))) : null;
                    Double prev = row.get("zjsj") != null ? Formatting.parsePositive(String.valueOf(row.get("zjsj"))) : null;
                    listing.put(code, Quote.create(p, prev, stamp, "东方财富"));
                }
                int total = Formatting.asInt(data.get("total"), -1);
                complete = (total == rows.size() && listing.size() == spec.expectedListedCount);
            } catch (Exception ignored) {
            }
            return new EmListingResult(listing, complete);
        }

        static Quote mergeDayClose(Quote known, Double close, Double previous, ShanghaiTime stamp, String source) {
            if (known != null && stamp.equals(known.stamp)) {
                return Quote.create(known.price, known.previous != null ? known.previous : previous, stamp, known.source);
            }
            return Quote.create(close, previous, stamp, source);
        }

        private Quote cachedDayClose(String code, ShanghaiTime stamp) {
            SavedQuote cached;
            if (code.equals(state.baseCode)) {
                cached = state.baseQuote;
            } else {
                DcePairCache pair = state.rows.get(state.baseCode + "/" + code);
                if (pair == null || !pair.dayClose || !stamp.formatDate().equals(pair.tradeDate)) return null;
                cached = pair.far;
                if (cached == null || !stamp.formatTimestamp().equals(cached.timeIso)) return null;
                return Quote.create(cached.price, cached.previous, stamp, cached.source);
            }
            if (cached == null || !cached.dayClose || !stamp.formatDate().equals(cached.tradeDate)
                || !stamp.formatTimestamp().equals(cached.timeIso)) return null;
            return Quote.create(cached.price, cached.previous, stamp, cached.source);
        }

        @SuppressWarnings("unchecked")
        private Map<String, Quote> fetchDayCloses(List<String> codes, ShanghaiTime closeStamp) {
            Map<String, Quote> result = new LinkedHashMap<String, Quote>();
            if (codes == null || codes.isEmpty()) return result;
            // 新浪日盘收盘
            try {
                List<String> reqNames = new ArrayList<String>(codes.size());
                for (String c : codes) reqNames.add("nf_" + c);
                Set<String> wanted = new HashSet<String>(codes);
                String text = QuoteHttp.getGb18030("https://hq.sinajs.cn/list=" + joinCsv(reqNames));
                Matcher m = sinaRegex.matcher(text);
                while (m.find()) {
                    String code = m.group(1);
                    if (!wanted.contains(code)) continue;
                    String[] f = m.group(2).split(",", -1);
                    if (f.length < 18 || !f[0].equals(spec.sinaNamePrefix + code.substring(spec.symbol.length()))) {
                        continue;
                    }
                    ShanghaiTime d = ShanghaiTime.parseDate(f[17]);
                    Integer sec = ShanghaiTime.parseHhMmSsSeconds(f[1]);
                    if (d == null || sec == null) continue;
                    int clock = sec.intValue();
                    if (d.sameDate(closeStamp) && clock >= closeStamp.secondsOfDay() && clock < NIGHT_OPEN_SEC) {
                        Double closeP = Formatting.parsePositive(f[5]);
                        Double lastP = Formatting.parsePositive(f[8]);
                        Double prev = Formatting.parsePositive(f[10]);
                        if (closeP != null && lastP != null && Math.abs(closeP.doubleValue() - lastP.doubleValue()) < 1e-6) {
                            Quote q = Quote.create(closeP, prev, closeStamp, "新浪日盘收盘");
                            if (q != null) result.put(code, q);
                        }
                    }
                }
            } catch (Exception ignored) {
            }

            List<String> missing = new ArrayList<String>();
            for (String code : codes) {
                Quote current = result.get(code);
                if (current == null || current.previous == null) {
                    Quote cached = cachedDayClose(code, closeStamp);
                    if (current == null && cached != null) result.put(code, cached);
                    else if (current != null && cached != null && cached.previous != null) {
                        result.put(code, mergeDayClose(current, null, cached.previous, closeStamp, current.source));
                    }
                    if (result.get(code) == null || result.get(code).previous == null) missing.add(code);
                }
            }
            if (!missing.isEmpty()) {
                try {
                    Set<String> wanted = new HashSet<String>(missing);
                    Map<String, Object> data = QuoteHttp.getJsonObject(
                        "https://futsseapi.eastmoney.com/list/DCE?orderBy=dm&sort=asc&pageSize=500&pageIndex=0");
                    if (data != null && data.get("list") instanceof List<?>) {
                        for (Object item : (List<?>) data.get("list")) {
                            if (!(item instanceof Map<?, ?>)) continue;
                            Map<String, Object> row = (Map<String, Object>) item;
                            String code = row.get("dm") != null ? String.valueOf(row.get("dm")).toUpperCase(Locale.US) : "";
                            String uid = row.get("uid") != null ? String.valueOf(row.get("uid")) : "";
                            if (!wanted.contains(code) || !uid.equals("DCE|" + code.toLowerCase(Locale.US))) continue;
                            Long utime = Formatting.asLong(row.get("utime"));
                            Long spsj = Formatting.asLong(row.get("spsj"));
                            if (utime == null || spsj == null) continue;
                            ShanghaiTime updated = ShanghaiTime.fromEpochSeconds(utime.longValue());
                            ShanghaiTime closing = ShanghaiTime.fromEpochSeconds(spsj.longValue());
                            Integer jysjSec = row.get("jysj") != null ? ShanghaiTime.parseHhMmSsSeconds(String.valueOf(row.get("jysj"))) : null;
                            if (jysjSec == null) continue;
                            if (closing.equals(closeStamp)
                                && updated.compareTo(closeStamp) >= 0
                                && updated.compareTo(closeStamp.dateOnly().withSecondsOfDay(NIGHT_OPEN_SEC)) < 0
                                && jysjSec.intValue() == updated.secondsOfDay()) {
                                Double rp = row.get("rp") != null ? Formatting.parsePositive(String.valueOf(row.get("rp"))) : null;
                                Double p = row.get("p") != null ? Formatting.parsePositive(String.valueOf(row.get("p"))) : null;
                                Double prev = row.get("zjsj") != null ? Formatting.parsePositive(String.valueOf(row.get("zjsj"))) : null;
                                Double close = rp != null && rp.equals(p) ? rp : null;
                                Quote q = mergeDayClose(result.get(code), close, prev, closeStamp, "东方财富日盘收盘");
                                if (q != null) result.put(code, q);
                            }
                        }
                    }
                } catch (Exception ignored) {
                }
            }
            return result;
        }

        private static Map<String, Quote> filterValid(Map<String, Quote> quotes, List<String> codes, DceSession sess, ShanghaiTime anchor) {
            Map<String, Quote> valid = new LinkedHashMap<String, Quote>();
            if (sess.start == null || quotes == null) return valid;
            for (String c : codes) {
                Quote q = quotes.get(c);
                if (q == null) continue;
                if (q.stamp.compareTo(sess.start) < 0 || q.stamp.compareTo(sess.end) > 0) continue;
                double age = ShanghaiTime.diffSeconds(anchor, q.stamp);
                if (age >= -5.0 && age <= 180.0) valid.put(c, q);
            }
            return valid;
        }

        private static Map<String, Quote[]> matchPairs(String[] codes, Map<String, Quote> primary, Map<String, Quote> backup) {
            String baseCode = codes[0];
            Map<String, Quote[]> fromPrimary = matchWithNear(codes, primary.get(baseCode), primary, backup);
            Map<String, Quote[]> fromBackup = matchWithNear(codes, backup.get(baseCode), primary, backup);
            return fromPrimary.size() >= fromBackup.size() ? fromPrimary : fromBackup;
        }

        private static Map<String, Quote[]> matchWithNear(String[] codes, Quote near, Map<String, Quote> primary, Map<String, Quote> backup) {
            Map<String, Quote[]> rows = new LinkedHashMap<String, Quote[]>();
            if (near == null) return rows;
            for (int i = 1; i < codes.length; i++) {
                String c = codes[i];
                Quote far = null;
                Quote pFar = primary.get(c);
                Quote bFar = backup.get(c);
                if (pFar != null && Math.abs(ShanghaiTime.diffSeconds(near.stamp, pFar.stamp)) <= 30L) far = pFar;
                else if (bFar != null && Math.abs(ShanghaiTime.diffSeconds(near.stamp, bFar.stamp)) <= 30L) far = bFar;
                if (far != null) rows.put(c, new Quote[] { near, far });
            }
            return rows;
        }

        private String listingStatus(String code, DceSession sess) {
            if (state.listed.contains(code)) return "已挂牌";
            if (sess.tradeDay.formatDate().equals(state.listingDay)) return "未挂牌";
            return "挂牌待确认";
        }

        private void addListed(Collection<String> codes) {
            Set<String> set = new HashSet<String>(state.listed);
            set.addAll(codes);
            List<String> sorted = new ArrayList<String>(set);
            Collections.sort(sorted);
            state.listed = sorted;
        }

        private static boolean isRecess(DceSession s) {
            return "盘中休市".equals(s.mode) || "午间休市".equals(s.mode) || "夜盘休市".equals(s.mode);
        }

        private boolean isRecessColdEmpty(DceSession s) {
            return isRecess(s) && state.baseQuote == null && state.rows.isEmpty();
        }

        private boolean needsRecessFinalize(DceSession s, String sessKey) {
            if (!isRecess(s)) return false;
            if (isRecessColdEmpty(s)) return true;
            return !sessKey.equals(finalizedRecessKey);
        }

        List<String> dayCloseMissing(DceSession s, String[] codes) {
            List<String> missing = new ArrayList<String>();
            if (!"日盘收盘".equals(s.mode) && !"收盘".equals(s.mode) && !"休市".equals(s.mode)) return missing;
            Set<String> tradeSet = new HashSet<String>(Arrays.asList(MarketCalendar.dceMainContracts(spec.symbol, s.tradeDay)));
            String baseCode = codes[0];
            if (!tradeSet.contains(baseCode) || "未挂牌".equals(listingStatus(baseCode, s))) return missing;

            String dayStr = s.tradeDay.formatDate();
            String closeIso = lastSessionWindow(s)[1].formatTimestamp();
            if (state.baseQuote == null || !baseCode.equals(state.baseCode) || !state.baseQuote.dayClose
                || !dayStr.equals(state.baseQuote.tradeDate) || !closeIso.equals(state.baseQuote.timeIso)
                || state.baseQuote.change == null || state.baseQuote.changePct == null) {
                missing.add(baseCode);
            }
            for (int i = 1; i < codes.length; i++) {
                String farCode = codes[i];
                if (!tradeSet.contains(farCode)) continue;
                String key = baseCode + "/" + farCode;
                DcePairCache pair = state.rows.get(key);
                boolean pairValid = pair != null && pair.dayClose && dayStr.equals(pair.tradeDate)
                    && pair.near != null && pair.far != null
                    && closeIso.equals(pair.near.timeIso) && closeIso.equals(pair.far.timeIso)
                    && pair.far.change != null && pair.far.changePct != null;
                if (!pairValid && !"未挂牌".equals(listingStatus(farCode, s))) {
                    missing.add(farCode);
                }
            }
            return missing;
        }

        public DceSnapshotResult snapshot(boolean manual) {
            synchronized (lock) {
                int curVer = viewVersion.get();
                if (curVer != appliedViewVersion) {
                    appliedViewVersion = curVer;
                    activeSessionKey = "";
                    finalizedRecessKey = "";
                    lastCloseRetryTick = -999999L;
                }
                ensureLoaded();
                ShanghaiTime now = MarketCalendar.nowShanghai();
                DceSession sess = computeSession(now);
                String[] codes = MarketCalendar.dceMainContracts(spec.symbol, sess.contractDay);
                long nowTick = MonotonicClock.elapsedMs();
                String sessKey = sess.mode + "|" + sess.tradeDay.formatDate() + "|"
                    + (sess.start != null ? sess.start.formatTimestamp() : "");

                if (sess.start != null && (!sessKey.equals(activeSessionKey) || manual || (nowTick - lastFetchTick) >= 4500L)) {
                    if (!sessKey.equals(activeSessionKey)) lastListCheckTick = -999999L;
                    activeSessionKey = sessKey;
                    lastFetchTick = nowTick;
                    refreshActive(sess, codes);
                    saveState();
                } else {
                    List<String> closeMissing = dayCloseMissing(sess, codes);
                    if (!closeMissing.isEmpty()) {
                        ShanghaiTime[] win = lastSessionWindow(sess);
                        if (now.compareTo(win[1].addSeconds(120)) >= 0 && (manual || (nowTick - lastCloseRetryTick) >= 120000L)) {
                            lastCloseRetryTick = nowTick;
                            fillDayClose(sess, codes, closeMissing, win[0], win[1]);
                            saveState();
                        }
                    } else if (needsRecessFinalize(sess, sessKey)) {
                        ShanghaiTime[] win = lastSessionWindow(sess);
                        boolean coldEmpty = isRecessColdEmpty(sess);
                        if (now.compareTo(win[1].addSeconds(15)) >= 0 && (manual || !coldEmpty || (nowTick - lastCloseRetryTick) >= 120000L)) {
                            lastCloseRetryTick = nowTick;
                            fillRecessCold(sess, codes);
                            if (!isRecessColdEmpty(sess)) finalizedRecessKey = sessKey;
                            saveState();
                        }
                    }
                }

                ShanghaiTime after = MarketCalendar.nowShanghai();
                DceSession afterSess = computeSession(after);
                String[] afterCodes = MarketCalendar.dceMainContracts(spec.symbol, afterSess.contractDay);
                String afterKey = afterSess.mode + "|" + afterSess.tradeDay.formatDate() + "|"
                    + (afterSess.start != null ? afterSess.start.formatTimestamp() : "");
                double wait = ShanghaiTime.diffSeconds(afterSess.end, after);
                if (afterSess.start != null) {
                    wait = Math.min(wait, 5.0);
                } else if (!dayCloseMissing(afterSess, afterCodes).isEmpty()) {
                    wait = Math.min(wait, 120.0);
                } else if (needsRecessFinalize(afterSess, afterKey)) {
                    ShanghaiTime[] win = lastSessionWindow(afterSess);
                    double toReady = ShanghaiTime.diffSeconds(win[1].addSeconds(15), after);
                    wait = Math.min(wait, toReady > 0.0 ? toReady : 120.0);
                }

                TableGroup group = buildGroup(afterSess, afterCodes, after);
                boolean hasError = group.statusWarn;
                if (!hasError) {
                    for (TableRowItem r : group.rows) {
                        if (r.showWarnDot) { hasError = true; break; }
                    }
                }
                DceSnapshotResult res = new DceSnapshotResult();
                res.group = group;
                res.tradeDate = afterSess.tradeDay.formatDate();
                res.mode = afterSess.mode;
                res.nextRefreshMs = Math.max(500, (int) Math.round(wait * 1000.0));
                res.isLive = (afterSess.start != null);
                res.hasError = hasError;
                return res;
            }
        }

        private Map<String, Quote> queryEastMoneyValid(DceSession sess, List<String> codes, ShanghaiTime fixedAnchor) {
            EmListingResult res = fetchEastMoneyDce();
            ShanghaiTime anchor = fixedAnchor != null ? fixedAnchor : MarketCalendar.nowShanghai();
            if (!res.listing.isEmpty()) {
                String monthFloor = String.format(Locale.US, "%s%02d%02d", spec.symbol, sess.tradeDay.year % 100, sess.tradeDay.month);
                Set<String> merged = new HashSet<String>(state.listed);
                merged.addAll(res.listing.keySet());
                List<String> kept = new ArrayList<String>();
                for (String c : merged) {
                    if (c.compareTo(monthFloor) >= 0) kept.add(c);
                }
                Collections.sort(kept);
                state.listed = kept;
            }
            if (res.complete && sess.start != null) {
                boolean anyInSess = false;
                for (Quote q : res.listing.values()) {
                    if (q != null && q.stamp.compareTo(sess.start) >= 0 && q.stamp.compareTo(sess.end) <= 0) {
                        anyInSess = true;
                        break;
                    }
                }
                if (anyInSess) state.listingDay = sess.tradeDay.formatDate();
            }
            return filterValid(res.listing, codes, sess, anchor);
        }

        private void refreshActive(DceSession sess, String[] codes) {
            boolean needLookup = false;
            for (String c : codes) {
                if ("挂牌待确认".equals(listingStatus(c, sess))) { needLookup = true; break; }
            }
            long nowTick = MonotonicClock.elapsedMs();
            boolean refreshedListing = needLookup && (nowTick - lastListCheckTick) >= 120000L;
            Map<String, Quote> backup = new LinkedHashMap<String, Quote>();
            if (refreshedListing) {
                lastListCheckTick = nowTick;
                backup = queryEastMoneyValid(sess, Arrays.asList(codes), null);
            }
            List<String> listed = new ArrayList<String>();
            List<String> targets = new ArrayList<String>();
            for (String c : codes) {
                String st = listingStatus(c, sess);
                if ("已挂牌".equals(st)) {
                    listed.add(c);
                    targets.add(c);
                } else if (refreshedListing && "挂牌待确认".equals(st)) {
                    targets.add(c);
                }
            }
            Map<String, Quote> primary = new LinkedHashMap<String, Quote>();
            if (!targets.isEmpty()) {
                primary = filterValid(fetchSinaDce(targets, sess), targets, sess, MarketCalendar.nowShanghai());
                if (!primary.isEmpty()) addListed(primary.keySet());
            }
            Map<String, Quote[]> pairs = matchPairs(codes, primary, backup);
            if (!refreshedListing && pairs.size() < Math.max(0, listed.size() - 1)) {
                backup = queryEastMoneyValid(sess, listed, null);
                pairs = matchPairs(codes, primary, backup);
            }

            currentPairs.clear();
            currentBase = null;
            String baseCode = codes[0];
            Quote nearQuote = !pairs.isEmpty() ? pairs.values().iterator().next()[0]
                : (primary.containsKey(baseCode) ? primary.get(baseCode) : backup.get(baseCode));
            String sessIso = sess.start.formatTimestamp();
            String dayStr = sess.tradeDay.formatDate();

            if (nearQuote != null) {
                String stampIso = nearQuote.stamp.formatTimestamp();
                if (state.baseQuote == null || !baseCode.equals(state.baseCode)
                    || stampIso.compareTo(state.baseQuote.timeIso) >= 0) {
                    currentBase = baseCode;
                    state.baseCode = baseCode;
                    SavedQuote sq = SavedQuote.fromQuote(nearQuote, sess.mode, false);
                    sq.sessionIso = sessIso;
                    sq.tradeDate = dayStr;
                    sq.dayClose = false;
                    state.baseQuote = sq;
                }
            }
            for (Map.Entry<String, Quote[]> kv : pairs.entrySet()) {
                String key = baseCode + "/" + kv.getKey();
                SavedQuote nearSq = SavedQuote.fromQuote(kv.getValue()[0], sess.mode, false);
                SavedQuote farSq = SavedQuote.fromQuote(kv.getValue()[1], sess.mode, false);
                DcePairCache old = state.rows.get(key);
                if (old != null && old.near != null && old.far != null) {
                    if (nearSq.timeIso.compareTo(old.near.timeIso) < 0 || farSq.timeIso.compareTo(old.far.timeIso) < 0) {
                        continue;
                    }
                }
                currentPairs.add(key);
                DcePairCache pc = new DcePairCache();
                pc.near = nearSq;
                pc.far = farSq;
                pc.sessionIso = sessIso;
                pc.tradeDate = dayStr;
                pc.dayClose = false;
                state.rows.put(key, pc);
            }

            Map<String, DcePairCache> kept = new LinkedHashMap<String, DcePairCache>();
            for (int i = 1; i < codes.length; i++) {
                String key = baseCode + "/" + codes[i];
                if (state.rows.containsKey(key)) kept.put(key, state.rows.get(key));
            }
            state.rows = kept;
        }

        private void fillDayClose(DceSession sess, String[] codes, List<String> missing, ShanghaiTime winStart, ShanghaiTime closeStamp) {
            Map<String, Quote> quotes = fetchDayCloses(missing, closeStamp);
            if (!quotes.isEmpty()) addListed(quotes.keySet());
            String baseCode = codes[0];
            String sessIso = winStart.formatTimestamp();
            String dayStr = sess.tradeDay.formatDate();
            String closeIso = closeStamp.formatTimestamp();
            if (quotes.containsKey(baseCode)) {
                state.baseCode = baseCode;
                SavedQuote sq = SavedQuote.fromQuote(quotes.get(baseCode), "日盘收盘", true);
                sq.sessionIso = sessIso;
                sq.tradeDate = dayStr;
                sq.dayClose = true;
                state.baseQuote = sq;
            }
            if (state.baseQuote == null || !state.baseQuote.dayClose
                || !closeIso.equals(state.baseQuote.timeIso) || !baseCode.equals(state.baseCode)) {
                return;
            }
            for (int i = 1; i < codes.length; i++) {
                String c = codes[i];
                if (!quotes.containsKey(c)) {
                    DcePairCache existing = state.rows.get(baseCode + "/" + c);
                    if (existing != null && existing.dayClose && dayStr.equals(existing.tradeDate)
                        && existing.far != null && closeIso.equals(existing.far.timeIso)) existing.near = state.baseQuote;
                    continue;
                }
                DcePairCache pc = new DcePairCache();
                pc.near = state.baseQuote;
                pc.far = SavedQuote.fromQuote(quotes.get(c), "日盘收盘", true);
                pc.sessionIso = sessIso;
                pc.tradeDate = dayStr;
                pc.dayClose = true;
                state.rows.put(baseCode + "/" + c, pc);
            }
        }

        private void fillRecessCold(DceSession sess, String[] codes) {
            ShanghaiTime[] win = lastSessionWindow(sess);
            DceSession lastSess = new DceSession();
            lastSess.mode = "夜盘休市".equals(sess.mode) ? "夜盘" : "日盘";
            lastSess.tradeDay = sess.tradeDay;
            lastSess.contractDay = sess.contractDay;
            lastSess.start = win[0];
            lastSess.end = win[1];

            List<String> codeList = Arrays.asList(codes);
            Map<String, Quote> primary = filterValid(fetchSinaDce(codeList, lastSess), codeList, lastSess, win[1]);
            Map<String, Quote> backup = new LinkedHashMap<String, Quote>();
            if (primary.size() < codes.length) {
                backup = queryEastMoneyValid(lastSess, codeList, win[1]);
            }
            if (!primary.isEmpty()) addListed(primary.keySet());

            Map<String, Quote[]> pairs = matchPairs(codes, primary, backup);
            String baseCode = codes[0];
            Quote nearQuote = !pairs.isEmpty() ? pairs.values().iterator().next()[0]
                : (primary.containsKey(baseCode) ? primary.get(baseCode) : backup.get(baseCode));
            String sessIso = win[0].formatTimestamp();
            String dayStr = sess.tradeDay.formatDate();
            if (nearQuote != null) {
                String stampIso = nearQuote.stamp.formatTimestamp();
                if (state.baseQuote == null || !baseCode.equals(state.baseCode)
                    || stampIso.compareTo(state.baseQuote.timeIso) >= 0) {
                    state.baseCode = baseCode;
                    SavedQuote sq = SavedQuote.fromQuote(nearQuote, lastSess.mode, false);
                    sq.sessionIso = sessIso;
                    sq.tradeDate = dayStr;
                    sq.dayClose = false;
                    state.baseQuote = sq;
                }
            }
            for (Map.Entry<String, Quote[]> kv : pairs.entrySet()) {
                String key = baseCode + "/" + kv.getKey();
                SavedQuote nearSq = SavedQuote.fromQuote(kv.getValue()[0], lastSess.mode, false);
                SavedQuote farSq = SavedQuote.fromQuote(kv.getValue()[1], lastSess.mode, false);
                DcePairCache old = state.rows.get(key);
                if (old != null && old.near != null && old.far != null) {
                    if (nearSq.timeIso.compareTo(old.near.timeIso) < 0 || farSq.timeIso.compareTo(old.far.timeIso) < 0) {
                        continue;
                    }
                }
                DcePairCache pc = new DcePairCache();
                pc.near = nearSq;
                pc.far = farSq;
                pc.sessionIso = sessIso;
                pc.tradeDate = dayStr;
                pc.dayClose = false;
                state.rows.put(key, pc);
            }
        }

        private static boolean isValidCachedPair(DcePairCache pair) {
            if (pair == null || pair.near == null || pair.far == null) return false;
            if (!pair.dayClose) return true;
            if (pair.tradeDate == null || pair.tradeDate.isEmpty()) return false;
            String expectedClose = pair.tradeDate + " 15:00:00";
            return expectedClose.equals(pair.near.timeIso) && expectedClose.equals(pair.far.timeIso);
        }

        private TableGroup buildGroup(DceSession sess, String[] codes, ShanghaiTime now) {
            String baseCode = codes[0];
            DateTerm baseTerm = MarketCalendar.personalHoldingDeadline(baseCode);
            ShanghaiTime[] win = sess.start != null ? new ShanghaiTime[] { sess.start, now } : lastSessionWindow(sess);
            String startIso = win[0].formatTimestamp();
            ShanghaiTime anchor = win[1];
            String dayStr = sess.tradeDay.formatDate();

            TableGroup group = new TableGroup();
            group.name = spec.displayName;
            group.code = baseCode;

            if (state.baseQuote != null && baseCode.equals(state.baseCode)) {
                boolean fresh = isSavedFresh(state.baseQuote.tradeDate, state.baseQuote.sessionIso, state.baseQuote.dayClose,
                    state.baseQuote.parsedTime(), sess, startIso, dayStr, anchor, baseCode.equals(currentBase));
                group.priceText = Formatting.formatNumber(Double.valueOf(state.baseQuote.price), spec.priceDigits, false, "");
                group.changePctText = Formatting.formatNumber(state.baseQuote.changePct, 2, true, "%");
                group.changePctValue = state.baseQuote.changePct;
                group.statusOrTimeText = fresh
                    ? ((state.baseQuote.timeIso != null && state.baseQuote.timeIso.length() >= 19)
                        ? state.baseQuote.timeIso.substring(11, 19) : state.baseQuote.timeIso)
                    : "上次有效";
                group.statusWarn = !fresh || state.baseQuote.changePct == null;
                group.toolTipText = "涨跌额 " + Formatting.formatNumber(state.baseQuote.change, spec.changeDigits, true, "")
                    + "\n" + state.baseQuote.source + " · " + state.baseQuote.timeIso;
            } else {
                String st = listingStatus(baseCode, sess);
                group.priceText = "—";
                group.changePctText = "—";
                group.statusOrTimeText = "已挂牌".equals(st) ? "暂无报价" : st;
                group.statusWarn = true;
                group.toolTipText = group.statusOrTimeText;
            }

            for (int i = 1; i < codes.length; i++) {
                String code = codes[i];
                DateTerm farTerm = MarketCalendar.personalHoldingDeadline(code);
                boolean estimated = farTerm.estimated || baseTerm.estimated;
                int days = ShanghaiTime.daysBetween(baseTerm.date, farTerm.date);
                String holdingWin = "个人持仓截止日 · " + baseCode + " " + baseTerm.date.formatDate()
                    + " · " + code + " " + farTerm.date.formatDate();

                TableRowItem item = new TableRowItem();
                item.code = code;
                item.daysText = Integer.toString(days);
                item.daysToolTip = holdingWin;
                item.annualToolTip = estimated ? "交易日历尚未覆盖持仓截止日，跨期天数及年化贴水为预估" : "年化贴水";

                String key = baseCode + "/" + code;
                DcePairCache pair = state.rows.get(key);
                if (isValidCachedPair(pair)) {
                    ShanghaiTime nearT = pair.near.parsedTime();
                    ShanghaiTime farT = pair.far.parsedTime();
                    ShanghaiTime stampDt = (nearT != null && farT != null && nearT.compareTo(farT) <= 0) ? nearT : farT;
                    boolean fresh = isSavedFresh(pair.tradeDate, pair.sessionIso, pair.dayClose, stampDt,
                        sess, startIso, dayStr, anchor, currentPairs.contains(key));
                    double basis = pair.near.price - pair.far.price;
                    double basisPct = basis / pair.near.price * 100.0;
                    Double annual = days > 0 ? Double.valueOf(basis / pair.near.price * 36500.0 / days) : null;

                    item.priceText = Formatting.formatNumber(Double.valueOf(pair.far.price), spec.priceDigits, false, "");
                    item.changePctText = Formatting.formatNumber(pair.far.changePct, 2, true, "%");
                    item.changePctValue = pair.far.changePct;
                    item.basisText = Formatting.formatNumber(Double.valueOf(basis), spec.priceDigits, true, "");
                    item.annualText = Formatting.formatNumber(annual, 2, true, "%");
                    item.showWarnDot = !fresh || pair.far.changePct == null;

                    List<String> tips = new ArrayList<String>();
                    if (!fresh) tips.add("上次有效");
                    tips.add("涨跌额 " + Formatting.formatNumber(pair.far.change, spec.changeDigits, true, ""));
                    tips.add("交易日 " + pair.tradeDate + " · 贴水率 " + Formatting.formatNumber(Double.valueOf(basisPct), 2, true, "%"));
                    tips.add(holdingWin + (estimated ? "（预估）" : ""));
                    tips.add(baseCode + " · " + Formatting.formatNumber(Double.valueOf(pair.near.price), spec.priceDigits, false, "")
                        + " · " + pair.near.source + " · " + pair.near.timeIso);
                    tips.add(code + " · " + pair.far.source + " · " + pair.far.timeIso);
                    item.toolTipText = joinLines(tips);
                } else {
                    String st = listingStatus(code, sess);
                    item.priceText = "—";
                    item.changePctText = "—";
                    item.basisText = "—";
                    item.annualText = "—";
                    item.showWarnDot = true;
                    item.toolTipText = ("已挂牌".equals(st) ? "暂无报价" : st) + "\n" + holdingWin;
                }
                group.rows.add(item);
            }
            return group;
        }

        private static boolean isSavedFresh(String tradeDate, String sessionIso, boolean dayClose, ShanghaiTime stamp,
                                            DceSession sess, String startIso, String dayStr, ShanghaiTime anchor, boolean current) {
            if (("日盘收盘".equals(sess.mode) || "收盘".equals(sess.mode) || "休市".equals(sess.mode)) && !dayClose) {
                return false;
            }
            if (stamp == null) return false;
            double age = ShanghaiTime.diffSeconds(anchor, stamp);
            return dayStr.equals(tradeDate) && startIso.equals(sessionIso) && (sess.start == null || current)
                && age >= -5.0 && age <= 180.0;
        }
    }

    public static final class TitleBarHelper {
        private TitleBarHelper() {}

        private static boolean hasMeta(String tradeDate, String mode) {
            return (tradeDate != null && !tradeDate.isEmpty()) || (mode != null && !mode.isEmpty());
        }

        public static String formatMetaText(String tradeDate, String mode) {
            String datePart = "";
            if (tradeDate != null && !tradeDate.isEmpty()) {
                datePart = tradeDate.length() >= 10 ? tradeDate.substring(5) : tradeDate;
            }
            String modePart = mode == null ? "" : mode;
            if (datePart.isEmpty()) return modePart;
            if (modePart.isEmpty()) return datePart;
            return datePart + " · " + modePart;
        }

        public static String resolveTitleBarMeta(BasisSnapshotView activeIndex, DceSnapshotResult activeIron, DceSnapshotResult activeMeal) {
            if (activeIndex != null && activeIndex.isLive && hasMeta(activeIndex.tradeDate, activeIndex.mode)) {
                return formatMetaText(activeIndex.tradeDate, activeIndex.mode);
            }
            if (activeIron != null && activeIron.isLive && hasMeta(activeIron.tradeDate, activeIron.mode)) {
                return formatMetaText(activeIron.tradeDate, activeIron.mode);
            }
            if (activeMeal != null && activeMeal.isLive && hasMeta(activeMeal.tradeDate, activeMeal.mode)) {
                return formatMetaText(activeMeal.tradeDate, activeMeal.mode);
            }
            if (activeIndex != null && hasMeta(activeIndex.tradeDate, activeIndex.mode)) {
                return formatMetaText(activeIndex.tradeDate, activeIndex.mode);
            }
            if (activeIron != null && hasMeta(activeIron.tradeDate, activeIron.mode)) {
                return formatMetaText(activeIron.tradeDate, activeIron.mode);
            }
            if (activeMeal != null && hasMeta(activeMeal.tradeDate, activeMeal.mode)) {
                return formatMetaText(activeMeal.tradeDate, activeMeal.mode);
            }
            return "连接中";
        }
    }

    private static String stripQuotes(String raw) {
        if (raw == null) return "";
        String s = raw.trim();
        if (s.length() >= 2 && s.charAt(0) == '"' && s.charAt(s.length() - 1) == '"') {
            return s.substring(1, s.length() - 1).trim();
        }
        return s;
    }

    private static String joinCsv(List<String> items) {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < items.size(); i++) {
            if (i > 0) sb.append(',');
            sb.append(items.get(i));
        }
        return sb.toString();
    }

    private static String joinLines(List<String> lines) {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < lines.size(); i++) {
            if (i > 0) sb.append('\n');
            sb.append(lines.get(i));
        }
        return sb.toString();
    }

    private static Map<String, Quote> awaitOrEmpty(Future<Map<String, Quote>> f) {
        if (f == null) return new LinkedHashMap<String, Quote>();
        try {
            Map<String, Quote> res = f.get();
            return res != null ? res : new LinkedHashMap<String, Quote>();
        } catch (InterruptedException ex) {
            Thread.currentThread().interrupt();
            throw new java.util.concurrent.CancellationException();
        } catch (Exception ex) {
            return new LinkedHashMap<String, Quote>();
        }
    }

    private static Quote awaitOrNull(Future<Quote> f) {
        if (f == null) return null;
        try {
            return f.get();
        } catch (InterruptedException ex) {
            Thread.currentThread().interrupt();
            throw new java.util.concurrent.CancellationException();
        } catch (Exception ex) {
            return null;
        }
    }
}
