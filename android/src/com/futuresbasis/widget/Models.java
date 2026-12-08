package com.futuresbasis.widget;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.math.BigDecimal;
import java.math.RoundingMode;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Calendar;
import java.util.Collection;
import java.util.Collections;
import java.util.GregorianCalendar;
import java.util.HashMap;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.TimeZone;

public final class Models {

    private Models() {}

    public static final class MonotonicClock {
        private static final long START_NS = System.nanoTime();

        private MonotonicClock() {}

        public static long elapsedMs() {
            return (System.nanoTime() - START_NS) / 1_000_000L;
        }
    }

    /**
     * Thread-safe Asia/Shanghai wall-clock date/time compatible with Android API 24+
     * without requiring java.time desugaring.
     */
    public static final class ShanghaiTime implements Comparable<ShanghaiTime> {
        public static final TimeZone ZONE = TimeZone.getTimeZone("GMT+08:00");

        public final int year;
        public final int month; // 1..12
        public final int day;   // 1..31
        public final int hour;  // 0..23
        public final int minute; // 0..59
        public final int second; // 0..59

        public ShanghaiTime(int year, int month, int day, int hour, int minute, int second) {
            this.year = year;
            this.month = month;
            this.day = day;
            this.hour = hour;
            this.minute = minute;
            this.second = second;
        }

        public static ShanghaiTime ofDate(int year, int month, int day) {
            return new ShanghaiTime(year, month, day, 0, 0, 0);
        }

        public static ShanghaiTime now() {
            return fromEpochMillis(System.currentTimeMillis());
        }

        public static ShanghaiTime fromEpochSeconds(long seconds) {
            return fromEpochMillis(seconds * 1000L);
        }

        public static ShanghaiTime fromEpochMillis(long millis) {
            GregorianCalendar cal = new GregorianCalendar(ZONE, Locale.US);
            cal.setTimeInMillis(millis);
            return new ShanghaiTime(
                cal.get(Calendar.YEAR),
                cal.get(Calendar.MONTH) + 1,
                cal.get(Calendar.DAY_OF_MONTH),
                cal.get(Calendar.HOUR_OF_DAY),
                cal.get(Calendar.MINUTE),
                cal.get(Calendar.SECOND)
            );
        }

        public long toEpochSeconds() {
            GregorianCalendar cal = new GregorianCalendar(ZONE, Locale.US);
            cal.setLenient(false);
            cal.set(year, month - 1, day, hour, minute, second);
            cal.set(Calendar.MILLISECOND, 0);
            return cal.getTimeInMillis() / 1000L;
        }

        public ShanghaiTime dateOnly() {
            return new ShanghaiTime(year, month, day, 0, 0, 0);
        }

        public ShanghaiTime withTime(int h, int m, int s) {
            return new ShanghaiTime(year, month, day, h, m, s);
        }

        public ShanghaiTime withSecondsOfDay(int secOfDay) {
            int h = secOfDay / 3600;
            int rem = secOfDay % 3600;
            int m = rem / 60;
            int s = rem % 60;
            return new ShanghaiTime(year, month, day, h, m, s);
        }

        public ShanghaiTime addDays(int delta) {
            GregorianCalendar cal = new GregorianCalendar(ZONE, Locale.US);
            cal.set(year, month - 1, day, hour, minute, second);
            cal.set(Calendar.MILLISECOND, 0);
            cal.add(Calendar.DAY_OF_MONTH, delta);
            return new ShanghaiTime(
                cal.get(Calendar.YEAR),
                cal.get(Calendar.MONTH) + 1,
                cal.get(Calendar.DAY_OF_MONTH),
                cal.get(Calendar.HOUR_OF_DAY),
                cal.get(Calendar.MINUTE),
                cal.get(Calendar.SECOND)
            );
        }

        public ShanghaiTime addSeconds(int delta) {
            return fromEpochSeconds(toEpochSeconds() + delta);
        }

        public int dayOfWeek() {
            GregorianCalendar cal = new GregorianCalendar(ZONE, Locale.US);
            cal.set(year, month - 1, day, 0, 0, 0);
            return cal.get(Calendar.DAY_OF_WEEK); // Calendar.SUNDAY..Calendar.SATURDAY
        }

        public int secondsOfDay() {
            return hour * 3600 + minute * 60 + second;
        }

        public boolean sameDate(ShanghaiTime other) {
            return other != null && year == other.year && month == other.month && day == other.day;
        }

        public static long diffSeconds(ShanghaiTime a, ShanghaiTime b) {
            return a.toEpochSeconds() - b.toEpochSeconds();
        }

        public static int daysBetween(ShanghaiTime start, ShanghaiTime end) {
            long diff = end.dateOnly().toEpochSeconds() - start.dateOnly().toEpochSeconds();
            return (int) Math.round(diff / 86400.0);
        }

        public String formatDate() {
            return String.format(Locale.US, "%04d-%02d-%02d", year, month, day);
        }

        public String formatCompactDate() {
            return String.format(Locale.US, "%04d%02d%02d", year, month, day);
        }

        public String formatTimestamp() {
            return String.format(Locale.US, "%04d-%02d-%02d %02d:%02d:%02d", year, month, day, hour, minute, second);
        }

        public String formatClock() {
            return String.format(Locale.US, "%02d:%02d:%02d", hour, minute, second);
        }

        public static ShanghaiTime parseDate(String raw) {
            if (raw == null) return null;
            String s = raw.trim();
            if (s.length() != 10 || s.charAt(4) != '-' || s.charAt(7) != '-') return null;
            try {
                int y = Integer.parseInt(s.substring(0, 4));
                int m = Integer.parseInt(s.substring(5, 7));
                int d = Integer.parseInt(s.substring(8, 10));
                if (!isValidDate(y, m, d)) return null;
                return ofDate(y, m, d);
            } catch (NumberFormatException ex) {
                return null;
            }
        }

        public static ShanghaiTime parseCompactDate(String raw) {
            if (raw == null) return null;
            String s = raw.trim();
            if (s.length() != 8) return null;
            try {
                int y = Integer.parseInt(s.substring(0, 4));
                int m = Integer.parseInt(s.substring(4, 6));
                int d = Integer.parseInt(s.substring(6, 8));
                if (!isValidDate(y, m, d)) return null;
                return ofDate(y, m, d);
            } catch (NumberFormatException ex) {
                return null;
            }
        }

        public static ShanghaiTime parseTimestamp(String raw) {
            if (raw == null) return null;
            String s = raw.trim();
            if (s.length() < 19 || s.charAt(4) != '-' || s.charAt(7) != '-' || s.charAt(13) != ':' || s.charAt(16) != ':') {
                return null;
            }
            char sep = s.charAt(10);
            if (sep != ' ' && sep != 'T') return null;
            try {
                int y = Integer.parseInt(s.substring(0, 4));
                int m = Integer.parseInt(s.substring(5, 7));
                int d = Integer.parseInt(s.substring(8, 10));
                int hh = Integer.parseInt(s.substring(11, 13));
                int mm = Integer.parseInt(s.substring(14, 16));
                int ss = Integer.parseInt(s.substring(17, 19));
                if (!isValidDate(y, m, d) || hh < 0 || hh > 23 || mm < 0 || mm > 59 || ss < 0 || ss > 59) return null;
                return new ShanghaiTime(y, m, d, hh, mm, ss);
            } catch (NumberFormatException ex) {
                return null;
            }
        }

        public static ShanghaiTime parseCompactTimestamp(String raw) {
            if (raw == null) return null;
            String s = raw.trim();
            if (s.length() != 14) return null;
            try {
                int y = Integer.parseInt(s.substring(0, 4));
                int m = Integer.parseInt(s.substring(4, 6));
                int d = Integer.parseInt(s.substring(6, 8));
                int hh = Integer.parseInt(s.substring(8, 10));
                int mm = Integer.parseInt(s.substring(10, 12));
                int ss = Integer.parseInt(s.substring(12, 14));
                if (!isValidDate(y, m, d) || hh < 0 || hh > 23 || mm < 0 || mm > 59 || ss < 0 || ss > 59) return null;
                return new ShanghaiTime(y, m, d, hh, mm, ss);
            } catch (NumberFormatException ex) {
                return null;
            }
        }

        public static Integer parseHhMmSsSeconds(String raw) {
            if (raw == null) return null;
            String s = raw.trim();
            while (s.length() < 6) s = "0" + s;
            if (s.length() != 6) return null;
            try {
                int hh = Integer.parseInt(s.substring(0, 2));
                int mm = Integer.parseInt(s.substring(2, 4));
                int ss = Integer.parseInt(s.substring(4, 6));
                if (hh < 0 || hh > 23 || mm < 0 || mm > 59 || ss < 0 || ss > 59) return null;
                return Integer.valueOf(hh * 3600 + mm * 60 + ss);
            } catch (NumberFormatException ex) {
                return null;
            }
        }

        private static boolean isValidDate(int y, int m, int d) {
            if (y < 1970 || y > 2200 || m < 1 || m > 12 || d < 1 || d > 31) return false;
            try {
                GregorianCalendar cal = new GregorianCalendar(ZONE, Locale.US);
                cal.setLenient(false);
                cal.set(y, m - 1, d, 0, 0, 0);
                cal.getTimeInMillis();
                return true;
            } catch (IllegalArgumentException ex) {
                return false;
            }
        }

        @Override
        public int compareTo(ShanghaiTime o) {
            if (year != o.year) return year - o.year;
            if (month != o.month) return month - o.month;
            if (day != o.day) return day - o.day;
            if (hour != o.hour) return hour - o.hour;
            if (minute != o.minute) return minute - o.minute;
            return second - o.second;
        }

        @Override
        public boolean equals(Object obj) {
            if (!(obj instanceof ShanghaiTime)) return false;
            return compareTo((ShanghaiTime) obj) == 0;
        }

        @Override
        public int hashCode() {
            int h = year;
            h = 31 * h + month;
            h = 31 * h + day;
            h = 31 * h + hour;
            h = 31 * h + minute;
            h = 31 * h + second;
            return h;
        }

        @Override
        public String toString() {
            return formatTimestamp();
        }
    }

    public static final class Quote {
        public double price;
        public Double previous;
        public Double change;
        public Double changePct;
        public ShanghaiTime stamp;
        public String source;

        public static Quote create(Double price, Double previous, ShanghaiTime stamp, String source) {
            if (price == null || Double.isNaN(price.doubleValue()) || Double.isInfinite(price.doubleValue()) || price.doubleValue() <= 0.0) {
                return null;
            }
            if (stamp == null) return null;
            double p = price.doubleValue();
            Double prev = (previous != null && !Double.isNaN(previous.doubleValue()) && !Double.isInfinite(previous.doubleValue()) && previous.doubleValue() > 0.0)
                ? previous : null;
            Double chg = prev != null ? Double.valueOf(p - prev.doubleValue()) : null;
            Double pct = (chg != null && prev != null && prev.doubleValue() > 0.0)
                ? Double.valueOf(chg.doubleValue() / prev.doubleValue() * 100.0) : null;
            Quote q = new Quote();
            q.price = p;
            q.previous = prev;
            q.change = chg;
            q.changePct = pct;
            q.stamp = stamp;
            q.source = source == null ? "" : source;
            return q;
        }
    }

    public static final class TableGroup {
        public String name;
        public String code;
        public String priceText;
        public String changePctText;
        public Double changePctValue;
        public String statusOrTimeText;
        public boolean statusWarn;
        public String toolTipText;
        public final List<TableRowItem> rows = new ArrayList<TableRowItem>();
    }

    public static final class TableRowItem {
        public String code;
        public boolean highlightCode;
        public String priceText;
        public String changePctText;
        public Double changePctValue;
        public String daysText;
        public String basisText;
        public String annualText;
        public boolean nearDelivery;
        public boolean showWarnDot;
        public String toolTipText;
        public String daysToolTip;
        public String annualToolTip;
    }

    public static final class BasisSnapshotView {
        public String tradeDate;
        public String mode;
        public boolean isLive;
        public boolean hasError;
        public String errorMessage;
        public int nextRefreshMs;
        public final List<TableGroup> groups = new ArrayList<TableGroup>();
    }

    public static final class BasisCatalog {
        public static final String[] ALL_SYMBOLS = new String[] { "IH", "IF", "IC", "IM", "I", "M" };
        public static final String[] INDEX_SYMBOLS = new String[] { "IH", "IF", "IC", "IM" };
        public static final String[] DEFAULT_SYMBOLS = new String[] { "IC", "IM", "I" };

        private BasisCatalog() {}

        public static boolean isIndexSymbol(String sym) {
            if (sym == null) return false;
            String n = sym.trim().toUpperCase(Locale.US);
            for (String idx : INDEX_SYMBOLS) {
                if (idx.equals(n)) return true;
            }
            return false;
        }

        public static List<String> normalizeEnabled(Collection<String> raw) {
            Set<String> picked = new HashSet<String>();
            if (raw != null) {
                for (String item : raw) {
                    if (item != null && !item.trim().isEmpty()) {
                        picked.add(item.trim().toUpperCase(Locale.US));
                    }
                }
            }
            List<String> result = new ArrayList<String>();
            for (String sym : ALL_SYMBOLS) {
                if (picked.contains(sym)) result.add(sym);
            }
            if (result.isEmpty()) {
                result.addAll(Arrays.asList(DEFAULT_SYMBOLS));
            }
            return result;
        }
    }

    public static final class WidgetSettings {
        public List<String> enabledSymbols;

        public List<String> getEnabledSymbols() {
            return BasisCatalog.normalizeEnabled(enabledSymbols);
        }

        public boolean isSymbolEnabled(String symbol) {
            if (symbol == null || symbol.trim().isEmpty()) return false;
            String target = symbol.trim().toUpperCase(Locale.US);
            List<String> active = getEnabledSymbols();
            for (String s : active) {
                if (s.equals(target)) return true;
            }
            return false;
        }

        public void setEnabledSymbols(Collection<String> symbols) {
            enabledSymbols = BasisCatalog.normalizeEnabled(symbols);
        }
    }

    public static final class FileUtil {
        private FileUtil() {}

        public static String readUtf8(File file) throws IOException {
            FileInputStream fis = new FileInputStream(file);
            try {
                ByteArrayOutputStream out = new ByteArrayOutputStream();
                byte[] buf = new byte[4096];
                int n;
                while ((n = fis.read(buf)) != -1) {
                    out.write(buf, 0, n);
                }
                return new String(out.toByteArray(), StandardCharsets.UTF_8);
            } finally {
                try { fis.close(); } catch (IOException ignored) {}
            }
        }

        public static void writeUtf8Atomic(File file, String content) {
            File tmp = null;
            try {
                File parent = file.getAbsoluteFile().getParentFile();
                if (!parent.isDirectory() && !parent.mkdirs() && !parent.isDirectory()) return;
                tmp = File.createTempFile(file.getName() + ".", ".tmp", parent);
                try (FileOutputStream out = new FileOutputStream(tmp)) {
                    out.write(content.getBytes(StandardCharsets.UTF_8));
                    out.getFD().sync();
                }
                // Android's rename(2) atomically replaces the destination on the same filesystem.
                if (tmp.renameTo(file)) tmp = null;
            } catch (IOException ignored) {
            } finally {
                if (tmp != null) tmp.delete();
            }
        }
    }

    public static final class SettingsStore {
        private SettingsStore() {}

        @SuppressWarnings("unchecked")
        public static WidgetSettings load(File file) {
            WidgetSettings s = new WidgetSettings();
            try {
                if (file == null || !file.exists()) return s;
                Map<String, Object> root = MiniJson.parseObject(FileUtil.readUtf8(file));
                if (root == null) return s;
                Object raw = root.get("EnabledSymbols");
                if (raw instanceof List<?>) {
                    List<String> list = new ArrayList<String>();
                    for (Object item : (List<?>) raw) {
                        if (item != null) list.add(String.valueOf(item));
                    }
                    s.setEnabledSymbols(list);
                }
            } catch (Exception ignored) {
            }
            return s;
        }

        public static void save(File file, WidgetSettings s) {
            if (file == null || s == null) return;
            Map<String, Object> root = new LinkedHashMap<String, Object>();
            root.put("EnabledSymbols", s.getEnabledSymbols());
            FileUtil.writeUtf8Atomic(file, MiniJson.stringify(root));
        }
    }

    public static final class Formatting {
        private Formatting() {}

        public static double roundAwayFromZero(double value, int digits) {
            BigDecimal bd = BigDecimal.valueOf(value).setScale(digits, RoundingMode.HALF_UP);
            double r = bd.doubleValue();
            return r == 0.0 ? 0.0 : r;
        }

        public static String formatNumber(Double value, int digits, boolean signed, String suffix) {
            if (value == null || Double.isNaN(value.doubleValue()) || Double.isInfinite(value.doubleValue())) {
                return "—";
            }
            double rounded = roundAwayFromZero(value.doubleValue(), digits);
            if (Math.abs(rounded) < Math.pow(10.0, -(digits + 1))) {
                rounded = 0.0;
            }
            String sign = (signed && rounded > 0.0) ? "+" : "";
            String fmt = "%." + digits + "f";
            return sign + String.format(Locale.US, fmt, rounded) + (suffix == null ? "" : suffix);
        }

        public static Double parsePositive(String raw) {
            if (raw == null) return null;
            String s = raw.trim();
            if (s.isEmpty() || "-".equals(s)) return null;
            try {
                double val = Double.parseDouble(s);
                if (Double.isNaN(val) || Double.isInfinite(val) || val <= 0.0) return null;
                return Double.valueOf(val);
            } catch (NumberFormatException ex) {
                return null;
            }
        }

        public static Double asDouble(Object obj) {
            if (obj == null) return null;
            if (obj instanceof Number) {
                double v = ((Number) obj).doubleValue();
                return (Double.isNaN(v) || Double.isInfinite(v)) ? null : Double.valueOf(v);
            }
            try {
                double v = Double.parseDouble(String.valueOf(obj).trim());
                return (Double.isNaN(v) || Double.isInfinite(v)) ? null : Double.valueOf(v);
            } catch (NumberFormatException ex) {
                return null;
            }
        }

        public static Long asLong(Object obj) {
            if (obj == null) return null;
            if (obj instanceof Long) return (Long) obj;
            if (obj instanceof Integer) return Long.valueOf(((Integer) obj).longValue());
            try {
                String s = String.valueOf(obj).trim();
                if (s.isEmpty()) return null;
                return Long.valueOf(Long.parseLong(s));
            } catch (NumberFormatException ex) {
                return null;
            }
        }

        public static int asInt(Object obj, int fallback) {
            Long lv = asLong(obj);
            return lv != null ? lv.intValue() : fallback;
        }
    }

    public static final class DateTerm {
        public final ShanghaiTime date;
        public final boolean estimated;

        public DateTerm(ShanghaiTime date, boolean estimated) {
            this.date = date;
            this.estimated = estimated;
        }
    }

    public static final class MarketCalendar {
        private static final Object CALENDAR_LOCK = new Object();
        private static final double CURRENT_YEAR_RETRY_HOURS = 24.0;
        private static final double NEXT_YEAR_RETRY_HOURS = 168.0; // 7 days

        private static final Set<Integer> BUILTIN_YEARS = Collections.unmodifiableSet(
            new HashSet<Integer>(Arrays.asList(2025, 2026, 2027))
        );
        private static final Set<ShanghaiTime> BUILTIN_HOLIDAYS = buildBuiltinHolidays();

        private static Set<ShanghaiTime> holidays = new HashSet<ShanghaiTime>(BUILTIN_HOLIDAYS);
        private static Set<Integer> coveredYears = new HashSet<Integer>(BUILTIN_YEARS);
        private static Map<String, List<String>> cachedYears = new LinkedHashMap<String, List<String>>();
        private static Map<String, String> lastChecked = new LinkedHashMap<String, String>();
        private static boolean cacheLoaded = false;
        private static File cacheFile = null;

        private MarketCalendar() {}

        public static void configureCacheFile(File file) {
            synchronized (CALENDAR_LOCK) {
                cacheFile = file;
                holidays = new HashSet<ShanghaiTime>(BUILTIN_HOLIDAYS);
                coveredYears = new HashSet<Integer>(BUILTIN_YEARS);
                cachedYears = new LinkedHashMap<String, List<String>>();
                lastChecked = new LinkedHashMap<String, String>();
                cacheLoaded = false;
            }
        }

        public static ShanghaiTime nowShanghai() {
            return ShanghaiTime.now();
        }

        private static boolean isAcceptableHolidayDate(ShanghaiTime dt, int year) {
            return dt.year == year || (dt.year == year - 1 && dt.month == 12 && dt.day >= 29);
        }

        private static List<ShanghaiTime> validateYearDates(Collection<ShanghaiTime> rawDates, int year) {
            if (rawDates == null || year < 2025 || year > 2100) return null;
            Set<ShanghaiTime> dedup = new HashSet<ShanghaiTime>();
            int inYearCount = 0;
            for (ShanghaiTime item : rawDates) {
                if (item == null) continue;
                ShanghaiTime d = item.dateOnly();
                if (!isAcceptableHolidayDate(d, year)) continue;
                if (dedup.add(d) && d.year == year) inYearCount++;
            }
            if (inYearCount < 10) return null;
            List<ShanghaiTime> sorted = new ArrayList<ShanghaiTime>(dedup);
            Collections.sort(sorted);
            return sorted;
        }

        @SuppressWarnings("unchecked")
        public static List<ShanghaiTime> parseHolidayCnJson(String json, int expectedYear) {
            if (json == null || json.trim().isEmpty() || expectedYear < 2025 || expectedYear > 2100) {
                return null;
            }
            try {
                Map<String, Object> root = MiniJson.parseObject(json);
                if (root == null || !root.containsKey("year") || !root.containsKey("days")) {
                    return null;
                }
                int parsedYear = Formatting.asInt(root.get("year"), -1);
                if (parsedYear != expectedYear) return null;

                Object rawDays = root.get("days");
                if (!(rawDays instanceof List<?>)) return null;
                List<?> days = (List<?>) rawDays;
                if (days.isEmpty()) return null;

                List<ShanghaiTime> dates = new ArrayList<ShanghaiTime>();
                for (Object item : days) {
                    if (!(item instanceof Map<?, ?>)) continue;
                    Map<String, Object> entry = (Map<String, Object>) item;
                    Object isOff = entry.get("isOffDay");
                    if (!(isOff instanceof Boolean) || !((Boolean) isOff).booleanValue()) continue;
                    Object dateObj = entry.get("date");
                    if (dateObj == null) continue;
                    ShanghaiTime dt = ShanghaiTime.parseDate(String.valueOf(dateObj));
                    if (dt != null && isAcceptableHolidayDate(dt, expectedYear)) {
                        dates.add(dt);
                    }
                }
                return validateYearDates(dates, expectedYear);
            } catch (Exception ex) {
                return null;
            }
        }

        @SuppressWarnings("unchecked")
        private static void ensureCacheLoadedLocked() {
            if (cacheLoaded) return;
            cacheLoaded = true;
            if (cacheFile == null || !cacheFile.exists()) return;
            try {
                Map<String, Object> root = MiniJson.parseObject(FileUtil.readUtf8(cacheFile));
                if (root == null) return;
                Object lcObj = root.get("LastChecked");
                if (lcObj instanceof Map<?, ?>) {
                    for (Map.Entry<?, ?> kv : ((Map<?, ?>) lcObj).entrySet()) {
                        if (kv.getKey() != null && kv.getValue() != null) {
                            String k = String.valueOf(kv.getKey());
                            String v = String.valueOf(kv.getValue());
                            if (!k.isEmpty() && !v.isEmpty()) lastChecked.put(k, v);
                        }
                    }
                }
                Object yearsObj = root.get("Years");
                if (yearsObj instanceof Map<?, ?>) {
                    for (Map.Entry<?, ?> kv : ((Map<?, ?>) yearsObj).entrySet()) {
                        if (kv.getKey() == null || !(kv.getValue() instanceof List<?>)) continue;
                        String key = String.valueOf(kv.getKey());
                        int year;
                        try {
                            year = Integer.parseInt(key);
                        } catch (NumberFormatException ex) {
                            continue;
                        }
                        if (BUILTIN_YEARS.contains(Integer.valueOf(year))) continue;
                        List<ShanghaiTime> parsed = new ArrayList<ShanghaiTime>();
                        for (Object ds : (List<?>) kv.getValue()) {
                            if (ds == null) continue;
                            ShanghaiTime dt = ShanghaiTime.parseDate(String.valueOf(ds));
                            if (dt != null) parsed.add(dt);
                        }
                        List<ShanghaiTime> valid = validateYearDates(parsed, year);
                        if (valid == null) continue;
                        List<String> norm = new ArrayList<String>(valid.size());
                        for (ShanghaiTime d : valid) {
                            holidays.add(d);
                            norm.add(d.formatDate());
                        }
                        coveredYears.add(Integer.valueOf(year));
                        cachedYears.put(key, norm);
                    }
                }
            } catch (Exception ignored) {
            }
        }

        private static void saveCacheLocked() {
            if (cacheFile == null) return;
            Map<String, Object> root = new LinkedHashMap<String, Object>();
            root.put("Years", cachedYears);
            root.put("LastChecked", lastChecked);
            FileUtil.writeUtf8Atomic(cacheFile, MiniJson.stringify(root));
        }

        public static List<Integer> getTargetYears(ShanghaiTime now) {
            List<Integer> years = new ArrayList<Integer>();
            if (now.month == 1 && now.year - 1 >= 2025) {
                years.add(Integer.valueOf(now.year - 1));
            }
            years.add(Integer.valueOf(now.year));
            // 1-10 月跳过下一年检查；11 月起检查下一年
            if (now.month >= 11) {
                years.add(Integer.valueOf(now.year + 1));
            }
            return years;
        }

        public static List<Integer> getYearsNeedingFetch(ShanghaiTime now, boolean force) {
            synchronized (CALENDAR_LOCK) {
                ensureCacheLoadedLocked();
                List<Integer> targets = getTargetYears(now);
                List<Integer> pending = new ArrayList<Integer>();
                for (Integer yObj : targets) {
                    int y = yObj.intValue();
                    if (coveredYears.contains(yObj)) continue;
                    if (!force) {
                        String key = Integer.toString(y);
                        String checkedIso = lastChecked.get(key);
                        ShanghaiTime lastDt = ShanghaiTime.parseTimestamp(checkedIso);
                        if (lastDt != null) {
                            double elapsedHours = ShanghaiTime.diffSeconds(now, lastDt) / 3600.0;
                            double cooldownHours = (y > now.year) ? NEXT_YEAR_RETRY_HOURS : CURRENT_YEAR_RETRY_HOURS;
                            if (elapsedHours >= 0.0 && elapsedHours < cooldownHours) {
                                continue;
                            }
                        }
                    }
                    pending.add(yObj);
                }
                return pending;
            }
        }

        public static void markYearChecked(int year, ShanghaiTime now) {
            synchronized (CALENDAR_LOCK) {
                ensureCacheLoadedLocked();
                lastChecked.put(Integer.toString(year), now.formatTimestamp());
                saveCacheLocked();
            }
        }

        public static boolean mergeYearHolidays(int year, Collection<ShanghaiTime> dates, ShanghaiTime now) {
            synchronized (CALENDAR_LOCK) {
                ensureCacheLoadedLocked();
                if (BUILTIN_YEARS.contains(Integer.valueOf(year))) return false;
                List<ShanghaiTime> valid = validateYearDates(dates, year);
                if (valid == null) return false;

                boolean changed = !coveredYears.contains(Integer.valueOf(year));
                List<String> norm = new ArrayList<String>(valid.size());
                for (ShanghaiTime d : valid) {
                    if (holidays.add(d)) changed = true;
                    norm.add(d.formatDate());
                }
                String key = Integer.toString(year);
                coveredYears.add(Integer.valueOf(year));
                cachedYears.put(key, norm);
                lastChecked.put(key, now.formatTimestamp());
                saveCacheLocked();
                return changed;
            }
        }

        private static Set<ShanghaiTime> buildBuiltinHolidays() {
            Set<ShanghaiTime> set = new HashSet<ShanghaiTime>();
            String[] dates = new String[] {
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
            for (String s : dates) {
                ShanghaiTime d = ShanghaiTime.parseDate(s);
                if (d != null) set.add(d);
            }
            return set;
        }

        public static boolean isYearCovered(int year) {
            synchronized (CALENDAR_LOCK) {
                ensureCacheLoadedLocked();
                return coveredYears.contains(Integer.valueOf(year));
            }
        }

        private static boolean isTradingDayLocked(ShanghaiTime day) {
            ShanghaiTime d = day.dateOnly();
            int dow = d.dayOfWeek();
            if (dow == Calendar.SATURDAY || dow == Calendar.SUNDAY) return false;
            return !holidays.contains(d);
        }

        public static boolean isTradingDay(ShanghaiTime day) {
            synchronized (CALENDAR_LOCK) {
                ensureCacheLoadedLocked();
                return isTradingDayLocked(day);
            }
        }

        public static ShanghaiTime adjacentTradingDay(ShanghaiTime day, int step) {
            synchronized (CALENDAR_LOCK) {
                ensureCacheLoadedLocked();
                ShanghaiTime d = day.dateOnly().addDays(step);
                while (!isTradingDayLocked(d)) {
                    d = d.addDays(step);
                }
                return d;
            }
        }

        public static boolean nightEnabled(ShanghaiTime day) {
            synchronized (CALENDAR_LOCK) {
                ensureCacheLoadedLocked();
                ShanghaiTime nextWeekday = day.dateOnly().addDays(1);
                while (nextWeekday.dayOfWeek() == Calendar.SATURDAY || nextWeekday.dayOfWeek() == Calendar.SUNDAY) {
                    nextWeekday = nextWeekday.addDays(1);
                }
                return isTradingDayLocked(day) && isTradingDayLocked(nextWeekday);
            }
        }

        public static DateTerm indexDeliveryDate(int year, int month) {
            synchronized (CALENDAR_LOCK) {
                ensureCacheLoadedLocked();
                ShanghaiTime first = ShanghaiTime.ofDate(year, month, 1);
                int daysToFriday = (Calendar.FRIDAY - first.dayOfWeek() + 7) % 7;
                ShanghaiTime thirdFriday = first.addDays(daysToFriday + 14);
                ShanghaiTime day = thirdFriday;
                while (coveredYears.contains(Integer.valueOf(day.year))) {
                    if (isTradingDayLocked(day)) {
                        return new DateTerm(day, false);
                    }
                    day = day.addDays(1);
                }
                return new DateTerm(thirdFriday, true);
            }
        }

        public static String[] dceMainContracts(String prefix, ShanghaiTime day) {
            String sym = (prefix == null ? "" : prefix.trim().toUpperCase(Locale.US));
            List<String> list = new ArrayList<String>(3);
            int[] targetMonths = new int[] { 1, 5, 9 };
            ShanghaiTime dayDate = day.dateOnly();
            for (int y = dayDate.year; y <= dayDate.year + 2 && list.size() < 3; y++) {
                for (int i = 0; i < targetMonths.length && list.size() < 3; i++) {
                    ShanghaiTime first = ShanghaiTime.ofDate(y, targetMonths[i], 1);
                    if (first.compareTo(dayDate) > 0) {
                        list.add(String.format(Locale.US, "%s%02d%02d", sym, y % 100, targetMonths[i]));
                    }
                }
            }
            return list.toArray(new String[list.size()]);
        }

        public static String[] ironContracts(ShanghaiTime day) {
            return dceMainContracts("I", day);
        }

        public static DateTerm personalHoldingDeadline(String code) {
            synchronized (CALENDAR_LOCK) {
                ensureCacheLoadedLocked();
                String trimmed = code == null ? "" : code.trim();
                if (trimmed.length() < 5) {
                    throw new IllegalArgumentException("Invalid contract code: " + code);
                }
                int digitsStart = trimmed.length() - 4;
                int year = 2000 + Integer.parseInt(trimmed.substring(digitsStart, digitsStart + 2));
                int month = Integer.parseInt(trimmed.substring(digitsStart + 2, digitsStart + 4));
                ShanghaiTime deliveryMonth = ShanghaiTime.ofDate(year, month, 1);
                ShanghaiTime deadline = deliveryMonth.addDays(-1);
                while (!isTradingDayLocked(deadline)) {
                    deadline = deadline.addDays(-1);
                }
                ShanghaiTime monthEnd = deliveryMonth.addDays(-1);
                boolean estimated = (!coveredYears.contains(Integer.valueOf(deadline.year)))
                    || (!coveredYears.contains(Integer.valueOf(monthEnd.year)));
                return new DateTerm(deadline, estimated);
            }
        }
    }
}
