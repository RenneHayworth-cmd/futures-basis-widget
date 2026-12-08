package com.futuresbasis.widget;

import java.io.File;
import java.util.*;
import java.util.concurrent.*;
import com.futuresbasis.widget.Models.*;
import com.futuresbasis.widget.BasisEngine.*;
import com.futuresbasis.widget.BasisEngine.IndexBasisEngine.ClosePairVal;

public final class AndroidCoreTest {
    private static int checks;
    private static final String CODE = "IH2612";
    private static ShanghaiTime t(String text) { return ShanghaiTime.parseTimestamp(text); }
    private static void check(boolean ok, String message) {
        if (!ok) throw new AssertionError(message);
        checks++;
    }
    private static SavedQuote saved(double price, Double prev, String time, String kind) {
        return SavedQuote.fromQuote(Quote.create(price, prev, t("2026-12-04 " + time), "样本"), kind, false);
    }
    private static void testLunch(double candidatePrice) {
        Map<String, SavedQuote> store = new HashMap<>();
        SavedQuote old = saved(2810, null, "11:29:55", "午休");
        old.spot = saved(2820, null, "11:30:00", "午休");
        store.put(CODE, old);
        SavedQuote candidate = saved(candidatePrice, 2800.0, "11:29:25", "午休");
        candidate.changeBasisVersion = 2;
        candidate.spot = saved(2821, null, "11:30:00", "午休");
        check(IndexBasisEngine.remember(store, CODE, candidate), "允许午休补昨结");
        SavedQuote row = store.get(CODE);
        check(old.timeIso.equals(row.timeIso) && row.price == 2810 && row.spot == old.spot, "保留最新成交与配对现货");
        TableRowItem item = IndexBasisEngine.buildIndexRow(CODE, true, "2026-12-18", false, row, false, "午休", row.parsedTime());
        check("+0.36%".equals(item.changePctText) && "+10.00".equals(item.basisText)
            && "+9.25%".equals(item.annualText) && !item.showWarnDot, "涨跌、基差和年化");
        check(!IndexBasisEngine.remember(store, CODE, saved(2808, null, "11:29:40", "午休")), "拒绝中间时间戳");
    }
    private static void testClose() {
        ShanghaiTime close = t("2026-12-04 15:00:00");
        List<String> codes = Collections.singletonList(CODE);
        SavedQuote cached = saved(2800, null, "15:00:00", "收盘");
        cached.spot = saved(2820, null, "15:00:00", "收盘");
        Map<String, Quote> sina = Collections.singletonMap(CODE, Quote.create(2800.0, null, close, "样本"));
        Map<String, Quote> partial = IndexBasisEngine.resolveCloseFutures(codes, sina, missing -> Collections.emptyMap(), null, close);
        check(partial.get(CODE).price == 2800 && partial.get(CODE).previous == null, "保留缺昨结的收盘价");
        TableRowItem pending = IndexBasisEngine.buildIndexRow(CODE, true, "2026-12-18", false, cached, true, "收盘", close);
        check("+20.00".equals(pending.basisText) && "—".equals(pending.changePctText) && pending.showWarnDot, "缺昨结仍显示基差并警示");
        SavedQuote reloaded = SavedQuote.fromMap(MiniJson.parseObject(MiniJson.stringify(cached.toMap())));
        Map<String, SavedQuote> rows = Collections.singletonMap(CODE, reloaded);
        IndexBasisEngine.CffexCloseSupplier previous = missing -> Collections.singletonMap(CODE, new ClosePairVal(null, 2807.8));
        Quote filled = IndexBasisEngine.resolveCloseFutures(codes, Collections.emptyMap(), previous, rows, close).get(CODE);
        check(filled.price == 2800 && filled.previous == 2807.8 && "-0.28%".equals(Formatting.formatNumber(filled.changePct, 2, true, "%")), "重载后补昨结");
        check(IndexBasisEngine.resolveCloseFutures(codes, Collections.emptyMap(), previous, rows, close.addDays(1)).isEmpty(), "禁止跨日拼接");
        reloaded.kind = "盘中";
        check(IndexBasisEngine.resolveCloseFutures(codes, Collections.emptyMap(), previous, rows, close).isEmpty(), "禁止使用盘中报价拼收盘");
    }
    private static void testEastMoney() {
        ShanghaiTime close = t("2026-12-07 15:00:00");
        Map<String, Object> fields = MiniJson.parseObject("{\"utime\":1796628497,\"spsj\":1796626800,\"jysj\":152817,\"rp\":2803.4,\"p\":2803.4,\"qrspj\":2799.4,\"zjsj\":2797.8}");
        Quote q = IndexBasisEngine.eastMoneyIndexQuote(fields, close);
        check(q != null && q.stamp.equals(close) && q.previous == 2797.8 && q.price == 2803.4, "收盘与昨结字段");
        check(IndexBasisEngine.eastMoneyIndexQuote(fields, close.addDays(-1)) == null, "拒绝跨日行情");
        fields.put("jysj", 152816);
        check(IndexBasisEngine.eastMoneyIndexQuote(fields, close) == null, "拒绝不一致时间");
        fields.put("jysj", 152817);
        fields.put("p", 2804);
        check(IndexBasisEngine.eastMoneyIndexQuote(fields, close) == null, "拒绝收盘与最新价不符");
        fields.put("p", 2803.4);
        fields.remove("zjsj");
        check(IndexBasisEngine.eastMoneyIndexQuote(fields, close).previous == null, "缺昨结不以昨收代替");
    }
    private static void testRollover(File dir) {
        Engines engines = Engines.get(dir);
        check(Engines.get(dir) == engines, "前台和小组件共享引擎");
        DceBasisEngine.DceSession late = DceBasisEngine.computeSession(t("2026-12-31 15:05:00"));
        for (DceCommoditySpec spec : Arrays.asList(DceCommoditySpec.IRON, DceCommoditySpec.MEAL)) {
            DceBasisEngine eng = new DceBasisEngine(spec, null);
            eng.ensureLoaded();
            String[] codes = MarketCalendar.dceMainContracts(spec.symbol, late.contractDay);
            check(eng.dayCloseMissing(late, codes).equals(Arrays.asList(spec.symbol + "2705", spec.symbol + "2709")),
                "换月补收盘 " + spec.symbol);
        }
        DceBasisEngine.DceSession night = DceBasisEngine.computeSession(t("2026-12-04 21:01:00"));
        check("夜盘".equals(night.mode) && "2026-12-07".equals(night.tradeDay.formatDate()), "周五夜盘归属周一");
    }
    private static void testResumePublication() {
        List<String> enabled = Arrays.asList("IH", "I", "M");
        WidgetSnapshotStore.MarketViews views = new WidgetSnapshotStore.MarketViews();
        BasisSnapshotView index = new BasisSnapshotView();
        TableGroup group = new TableGroup();
        group.code = "IH";
        index.groups.add(group);
        DceSnapshotResult iron = new DceSnapshotResult();
        iron.group = new TableGroup();
        DceSnapshotResult meal = new DceSnapshotResult();
        meal.group = new TableGroup();
        views.index = index; views.iron = iron; views.meal = meal;
        check(views.groupsFor(enabled).size() == enabled.size(), "完整前台快照");
        views = new WidgetSnapshotStore.MarketViews();
        views.iron = iron;
        check(views.groupsFor(enabled).size() == 1, "恢复前台后的单个回调不能发布整表");
        views.meal = meal;
        views.index = index;
        check(views.groupsFor(enabled).size() == enabled.size(), "全部市场返回后恢复发布");
        check(views.groupsFor(Arrays.asList("IM", "I", "M")).size() == 2, "旧股指不能冒充新选标的");
    }

    private static void testPartialDayClose(File dir) throws Exception {
        ShanghaiTime close = t("2026-12-04 15:00:00");
        SavedQuote spot = saved(2820, null, "15:00:00", "收盘");
        spot.confirmedClose = true;
        check(!IndexBasisEngine.isCompleteSpot(spot, "收盘", close), "现货缺昨收仍要补取");
        spot = saved(2820, 2810.0, "15:00:00", "收盘");
        spot.confirmedClose = true;
        check(IndexBasisEngine.isCompleteSpot(spot, "收盘", close), "现货昨收补齐");
        for (DceCommoditySpec spec : Arrays.asList(DceCommoditySpec.IRON, DceCommoditySpec.MEAL)) {
            DceBasisEngine.DceSession session = DceBasisEngine.computeSession(close.addSeconds(300));
            String[] codes = MarketCalendar.dceMainContracts(spec.symbol, session.contractDay);
            DceCacheState state = new DceCacheState();
            state.baseCode = codes[0];
            state.baseQuote = saved(800, null, "15:00:00", "日盘收盘");
            state.baseQuote.dayClose = true;
            state.baseQuote.tradeDate = close.formatDate();
            for (int i = 1; i < codes.length; i++) {
                DcePairCache pair = new DcePairCache();
                pair.near = state.baseQuote;
                pair.far = saved(790, i == 1 ? null : Double.valueOf(780.0), "15:00:00", "日盘收盘");
                pair.dayClose = true;
                pair.tradeDate = close.formatDate();
                state.rows.put(codes[0] + "/" + codes[i], pair);
            }
            File cache = new File(dir, spec.cacheFileName);
            FileUtil.writeUtf8Atomic(cache, MiniJson.stringify(state.toMap()));
            DceBasisEngine engine = new DceBasisEngine(spec, cache);
            engine.ensureLoaded();
            check(engine.dayCloseMissing(session, codes).equals(Arrays.asList(codes[0], codes[1])), "重载后只补缺昨结的合约");
            java.lang.reflect.Method render = DceBasisEngine.class.getDeclaredMethod("buildGroup",
                DceBasisEngine.DceSession.class, String[].class, ShanghaiTime.class);
            render.setAccessible(true);
            TableGroup group = (TableGroup) render.invoke(engine, session, codes, close.addSeconds(300));
            check(group.statusWarn && group.rows.get(0).showWarnDot && !"—".equals(group.rows.get(0).basisText),
                "缺昨结的收盘仍显示价差和警示");
            Quote partial = Quote.create(790.0, null, close, "新浪日盘收盘");
            Quote merged = DceBasisEngine.mergeDayClose(partial, null, 780.0, close, "东方财富日盘收盘");
            check(merged.price == 790 && merged.change == 10 && merged.previous == 780, "同日其他来源仅返回昨结");
            check(DceBasisEngine.mergeDayClose(partial, null, 780.0, close.addDays(1), "东方财富日盘收盘") == null,
                "远月前一日价不可拼接");
        }
    }
    private static void testStorage(File dir) throws Exception {
        File f = new File(dir, "shared.json");
        FileUtil.writeUtf8Atomic(f, "{\"v\":0}");
        ExecutorService pool = Executors.newFixedThreadPool(4);
        List<Future<?>> jobs = new ArrayList<>();
        try {
            for (int i = 0; i < 4; i++) {
                final int id = i;
                jobs.add(pool.submit(() -> {
                    for (int n = 0; n < 20; n++) {
                        FileUtil.writeUtf8Atomic(f, "{\"v\":" + id + "}");
                        if (!MiniJson.parseObject(FileUtil.readUtf8(f)).containsKey("v")) throw new AssertionError("缓存不完整");
                    }
                    return null;
                }));
            }
            for (Future<?> job : jobs) job.get(15, TimeUnit.SECONDS);
        } finally { pool.shutdownNow(); }
        check(f.isFile(), "并发覆写始终可读");
        File dest = new File(dir, "target-dir");
        check(dest.mkdir(), "准备替换失败测试");
        FileUtil.writeUtf8Atomic(dest, "test");
        check(dest.isDirectory(), "替换失败保留原目标");
        try {
            MiniJson.parse(String.join("", Collections.nCopies(128, "[")) + String.join("", Collections.nCopies(128, "]")));
            throw new AssertionError("未限制 JSON 深度");
        } catch (IllegalArgumentException expected) { checks++; }
    }
    public static void main(String[] args) throws Exception {
        File dir = new File(args[0]);
        testLunch(2805); testLunch(2810); testClose(); testEastMoney(); testRollover(dir); testResumePublication(); testPartialDayClose(dir); testStorage(dir);
        System.out.println("Android core checks passed: " + checks);
    }
}
