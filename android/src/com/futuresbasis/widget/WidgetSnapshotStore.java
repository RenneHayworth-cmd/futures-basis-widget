package com.futuresbasis.widget;

import com.futuresbasis.widget.BasisEngine.DceSnapshotResult;
import com.futuresbasis.widget.BasisEngine.HolidaySyncService;
import com.futuresbasis.widget.BasisEngine.TitleBarHelper;
import com.futuresbasis.widget.Models.BasisCatalog;
import com.futuresbasis.widget.Models.BasisSnapshotView;
import com.futuresbasis.widget.Models.FileUtil;
import com.futuresbasis.widget.Models.Formatting;
import com.futuresbasis.widget.Models.MarketCalendar;
import com.futuresbasis.widget.Models.SettingsStore;
import com.futuresbasis.widget.Models.ShanghaiTime;
import com.futuresbasis.widget.Models.TableGroup;
import com.futuresbasis.widget.Models.TableRowItem;

import java.io.File;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * Pure-Java pre-formatted snapshot cache shared between MainActivity and Android AppWidget.
 * Keeps RemoteViewsFactory.onDataSetChanged() fast (<2ms, zero network on binder thread).
 */
public final class WidgetSnapshotStore {

    public static final int TYPE_GROUP = 0;
    public static final int TYPE_CONTRACT = 1;

    public static final int SIGN_NEUTRAL = 0;
    public static final int SIGN_UP = 1;
    public static final int SIGN_DOWN = -1;

    private WidgetSnapshotStore() {}

    public static final class WidgetRow {
        public int type;
        public String name;
        public String code;
        public String priceText;
        public String changePctText;
        public int changeSign;
        public String statusOrTimeText;
        public boolean statusWarn;
        public String daysText;
        public String basisText;
        public String annualText;
        public boolean highlightCode;
        public boolean nearDelivery;
        public boolean showWarnDot;

        Map<String, Object> toMap() {
            Map<String, Object> m = new LinkedHashMap<String, Object>();
            m.put("t", Integer.valueOf(type));
            if (name != null) m.put("n", name);
            if (code != null) m.put("c", code);
            if (priceText != null) m.put("p", priceText);
            if (changePctText != null) m.put("pct", changePctText);
            m.put("s", Integer.valueOf(changeSign));
            if (statusOrTimeText != null) m.put("st", statusOrTimeText);
            if (statusWarn) m.put("sw", Boolean.TRUE);
            if (daysText != null) m.put("d", daysText);
            if (basisText != null) m.put("b", basisText);
            if (annualText != null) m.put("a", annualText);
            if (highlightCode) m.put("hl", Boolean.TRUE);
            if (nearDelivery) m.put("nd", Boolean.TRUE);
            if (showWarnDot) m.put("wd", Boolean.TRUE);
            return m;
        }

        static WidgetRow fromMap(Map<String, Object> m) {
            if (m == null) return null;
            WidgetRow r = new WidgetRow();
            r.type = Formatting.asInt(m.get("t"), TYPE_CONTRACT);
            r.name = str(m.get("n"));
            r.code = str(m.get("c"));
            r.priceText = str(m.get("p"));
            r.changePctText = str(m.get("pct"));
            r.changeSign = Formatting.asInt(m.get("s"), SIGN_NEUTRAL);
            r.statusOrTimeText = str(m.get("st"));
            r.statusWarn = bool(m.get("sw"));
            r.daysText = str(m.get("d"));
            r.basisText = str(m.get("b"));
            r.annualText = str(m.get("a"));
            r.highlightCode = bool(m.get("hl"));
            r.nearDelivery = bool(m.get("nd"));
            r.showWarnDot = bool(m.get("wd"));
            return r;
        }
    }

    public static final class WidgetSnapshot {
        public String metaText = "连接中";
        public boolean isLive;
        public boolean hasError;
        public String updatedAt = "";
        public long nextRefreshMs;
        public final List<WidgetRow> rows = new ArrayList<WidgetRow>();

        Map<String, Object> toMap() {
            Map<String, Object> m = new LinkedHashMap<String, Object>();
            m.put("meta", metaText);
            m.put("live", Boolean.valueOf(isLive));
            m.put("err", Boolean.valueOf(hasError));
            m.put("upd", updatedAt);
            if (nextRefreshMs > 0L) m.put("next", Long.valueOf(nextRefreshMs));
            List<Object> list = new ArrayList<Object>(rows.size());
            for (WidgetRow r : rows) {
                list.add(r.toMap());
            }
            m.put("rows", list);
            return m;
        }

        @SuppressWarnings("unchecked")
        static WidgetSnapshot fromMap(Map<String, Object> m) {
            WidgetSnapshot snap = new WidgetSnapshot();
            if (m == null) return snap;
            String meta = str(m.get("meta"));
            if (!meta.isEmpty()) snap.metaText = meta;
            snap.isLive = bool(m.get("live"));
            snap.hasError = bool(m.get("err"));
            snap.updatedAt = str(m.get("upd"));
            Long next = Formatting.asLong(m.get("next"));
            snap.nextRefreshMs = next != null ? Math.max(0L, next.longValue()) : 0L;
            Object rObj = m.get("rows");
            if (rObj instanceof List<?>) {
                for (Object item : (List<?>) rObj) {
                    if (item instanceof Map<?, ?>) {
                        WidgetRow wr = WidgetRow.fromMap((Map<String, Object>) item);
                        if (wr != null) snap.rows.add(wr);
                    }
                }
            }
            return snap;
        }
    }

    public static File snapshotFile(File baseDir) {
        File cacheDir = new File(baseDir, "basis_cache");
        if (!cacheDir.exists()) cacheDir.mkdirs();
        return new File(cacheDir, "widget_snapshot.json");
    }

    private static int signOf(Double val) {
        if (val == null || Math.abs(val.doubleValue()) < 1e-9) return SIGN_NEUTRAL;
        return val.doubleValue() > 0.0 ? SIGN_UP : SIGN_DOWN;
    }

    static final class MarketViews {
        BasisSnapshotView index;
        DceSnapshotResult iron;
        DceSnapshotResult meal;

        List<TableGroup> groupsFor(List<String> symbols) {
            List<TableGroup> groups = new ArrayList<TableGroup>();
            for (String symbol : symbols) {
                if ("I".equals(symbol)) {
                    if (iron != null && iron.group != null) groups.add(iron.group);
                } else if ("M".equals(symbol)) {
                    if (meal != null && meal.group != null) groups.add(meal.group);
                } else if (index != null) {
                    for (TableGroup group : index.groups) {
                        if (symbol.equalsIgnoreCase(group.code)) {
                            groups.add(group);
                            break;
                        }
                    }
                }
            }
            return groups;
        }
    }

    public static WidgetSnapshot buildSnapshot(
        List<String> enabledSymbols,
        BasisSnapshotView indexView,
        DceSnapshotResult ironResult,
        DceSnapshotResult mealResult
    ) {
        List<String> norm = BasisCatalog.normalizeEnabled(enabledSymbols);
        MarketViews views = new MarketViews();
        views.index = indexView;
        views.iron = ironResult;
        views.meal = mealResult;
        List<TableGroup> groups = views.groupsFor(norm);
        BasisSnapshotView activeIndex = null;
        for (TableGroup group : groups) {
            if (BasisCatalog.isIndexSymbol(group.code)) activeIndex = indexView;
        }
        DceSnapshotResult activeIron = norm.contains("I") ? ironResult : null;
        DceSnapshotResult activeMeal = norm.contains("M") ? mealResult : null;

        WidgetSnapshot snap = new WidgetSnapshot();
        snap.metaText = TitleBarHelper.resolveTitleBarMeta(activeIndex, activeIron, activeMeal);
        snap.isLive = (activeIndex != null && activeIndex.isLive)
            || (activeIron != null && activeIron.isLive)
            || (activeMeal != null && activeMeal.isLive);
        snap.hasError = (activeIndex != null && activeIndex.hasError)
            || (activeIron != null && activeIron.hasError)
            || (activeMeal != null && activeMeal.hasError);
        snap.updatedAt = MarketCalendar.nowShanghai().formatTimestamp();

        long minEngineWaitMs = Long.MAX_VALUE;
        if (activeIndex != null && activeIndex.nextRefreshMs > 0) {
            minEngineWaitMs = Math.min(minEngineWaitMs, activeIndex.nextRefreshMs);
        }
        if (activeIron != null && activeIron.nextRefreshMs > 0) {
            minEngineWaitMs = Math.min(minEngineWaitMs, activeIron.nextRefreshMs);
        }
        if (activeMeal != null && activeMeal.nextRefreshMs > 0) {
            minEngineWaitMs = Math.min(minEngineWaitMs, activeMeal.nextRefreshMs);
        }
        if (minEngineWaitMs == Long.MAX_VALUE) {
            minEngineWaitMs = 60_000L;
        }
        if (snap.isLive) {
            snap.nextRefreshMs = 60_000L;
        } else if (snap.hasError) {
            snap.nextRefreshMs = Math.min(180_000L, Math.max(60_000L, minEngineWaitMs));
        } else {
            snap.nextRefreshMs = Math.min(30L * 60_000L, Math.max(60_000L, minEngineWaitMs));
        }

        for (TableGroup g : groups) {
            WidgetRow gr = new WidgetRow();
            gr.type = TYPE_GROUP;
            gr.name = g.name == null ? "" : g.name;
            gr.code = g.code == null ? "" : g.code;
            gr.priceText = g.priceText == null ? "—" : g.priceText;
            gr.changePctText = g.changePctText == null ? "—" : g.changePctText;
            gr.changeSign = signOf(g.changePctValue);
            gr.statusOrTimeText = g.statusOrTimeText == null ? "" : g.statusOrTimeText;
            gr.statusWarn = g.statusWarn;
            snap.rows.add(gr);

            for (TableRowItem item : g.rows) {
                WidgetRow cr = new WidgetRow();
                cr.type = TYPE_CONTRACT;
                cr.code = item.code == null ? "" : item.code;
                cr.priceText = item.priceText == null ? "—" : item.priceText;
                cr.changePctText = item.changePctText == null ? "—" : item.changePctText;
                cr.changeSign = signOf(item.changePctValue);
                cr.daysText = item.daysText == null ? "—" : item.daysText;
                cr.basisText = item.basisText == null ? "—" : item.basisText;
                cr.annualText = item.annualText == null ? "—" : item.annualText;
                cr.highlightCode = item.highlightCode;
                cr.nearDelivery = item.nearDelivery;
                cr.showWarnDot = item.showWarnDot;
                snap.rows.add(cr);
            }
        }
        return snap;
    }

    public static void save(File baseDir, WidgetSnapshot snap) {
        if (baseDir == null || snap == null) return;
        FileUtil.writeUtf8Atomic(snapshotFile(baseDir), MiniJson.stringify(snap.toMap()));
    }

    public static WidgetSnapshot load(File baseDir) {
        try {
            File file = snapshotFile(baseDir);
            if (!file.exists()) return new WidgetSnapshot();
            return WidgetSnapshot.fromMap(MiniJson.parseObject(FileUtil.readUtf8(file)));
        } catch (Exception ex) {
            return new WidgetSnapshot();
        }
    }

    static long resolveAutoDelayMs(WidgetSnapshot snap) {
        if (snap == null) return 60_000L;
        if (snap.nextRefreshMs >= 60_000L) {
            return Math.min(30L * 60_000L, snap.nextRefreshMs);
        }
        return snap.isLive ? 60_000L : (15L * 60_000L);
    }

    static WidgetSnapshot refresh(File baseDir, boolean manual) throws InterruptedException {
        BasisEngine.Engines engines = BasisEngine.Engines.get(baseDir);
        ShanghaiTime now = MarketCalendar.nowShanghai();
        if (HolidaySyncService.syncMissingYears(now, false)) engines.invalidateViews();

        List<String> enabled = SettingsStore.load(new File(baseDir, "widget_settings.json")).getEnabledSymbols();
        List<String> indices = new ArrayList<String>();
        for (String symbol : enabled) {
            if (BasisCatalog.isIndexSymbol(symbol)) indices.add(symbol);
        }
        if (Thread.interrupted()) throw new InterruptedException();
        BasisSnapshotView index = indices.isEmpty() ? null : engines.index.snapshot(manual, indices);
        if (Thread.interrupted()) throw new InterruptedException();
        DceSnapshotResult iron = enabled.contains("I") ? engines.iron.snapshot(manual) : null;
        if (Thread.interrupted()) throw new InterruptedException();
        DceSnapshotResult meal = enabled.contains("M") ? engines.meal.snapshot(manual) : null;
        return buildSnapshot(enabled, index, iron, meal);
    }

    private static String str(Object o) {
        return o == null ? "" : String.valueOf(o);
    }

    private static boolean bool(Object o) {
        return (o instanceof Boolean) && ((Boolean) o).booleanValue();
    }
}
