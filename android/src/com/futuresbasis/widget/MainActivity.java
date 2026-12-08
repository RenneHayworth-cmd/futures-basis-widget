package com.futuresbasis.widget;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.DialogInterface;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.text.TextUtils;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import com.futuresbasis.widget.BasisEngine.DceBasisEngine;
import com.futuresbasis.widget.BasisEngine.DceSnapshotResult;
import com.futuresbasis.widget.BasisEngine.HolidaySyncService;
import com.futuresbasis.widget.BasisEngine.IndexBasisEngine;
import com.futuresbasis.widget.BasisEngine.TitleBarHelper;
import com.futuresbasis.widget.Models.BasisCatalog;
import com.futuresbasis.widget.Models.BasisSnapshotView;
import com.futuresbasis.widget.Models.MarketCalendar;
import com.futuresbasis.widget.Models.SettingsStore;
import com.futuresbasis.widget.Models.ShanghaiTime;
import com.futuresbasis.widget.Models.TableGroup;
import com.futuresbasis.widget.Models.TableRowItem;
import com.futuresbasis.widget.Models.WidgetSettings;

import java.io.File;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;

public class MainActivity extends Activity {

    private static final int COLOR_CANVAS = Color.parseColor("#F5F5F4");
    private static final int COLOR_SURFACE = Color.parseColor("#FAFAF9");
    private static final int COLOR_SUBTLE = Color.parseColor("#EAE8E4");
    private static final int COLOR_SIDEBAR = Color.parseColor("#F3F2F1");
    private static final int COLOR_LINE = Color.parseColor("#DCD9D4");
    private static final int COLOR_LINE_STRONG = Color.parseColor("#C2BEB8");
    private static final int COLOR_ACCENT = Color.parseColor("#2563EB");
    private static final int COLOR_ACCENT_SOFT = Color.parseColor("#E2ECFD");
    private static final int COLOR_INK = Color.parseColor("#1F2937");
    private static final int COLOR_INK_SECONDARY = Color.parseColor("#374151");
    private static final int COLOR_INK_MUTED = Color.parseColor("#525866");
    private static final int COLOR_UP = Color.parseColor("#BE123C");
    private static final int COLOR_DOWN = Color.parseColor("#128A46");
    private static final int COLOR_WARN = Color.parseColor("#B45309");
    private static final int COLOR_WARN_DOT = Color.parseColor("#D97706");

    private static final float[] COL_WEIGHTS = new float[] { 1.04f, 0.66f, 0.62f, 0.36f, 0.74f, 0.80f };
    private static final String[] SYMBOL_LABELS = new String[] {
        "上证50 (IH)",
        "沪深300 (IF)",
        "中证500 (IC)",
        "中证1000 (IM)",
        "铁矿石 (I)",
        "豆粕 (M)"
    };

    private final Handler mainHandler = new Handler(Looper.getMainLooper());

    private File settingsFile;
    private WidgetSettings settings;
    private IndexBasisEngine indexEngine;
    private DceBasisEngine ironEngine;
    private DceBasisEngine mealEngine;

    private TextView statusDot;
    private TextView metaLabel;
    private TextView refreshBtn;
    private LinearLayout rowsPanel;

    private static MainActivity resumedActivity; // Accessed only on the main thread.
    private boolean inForeground = false;
    private boolean fetchingIndex = false;
    private boolean fetchingIron = false;
    private boolean fetchingMeal = false;
    private boolean manualRefreshActive = false;
    private boolean syncingHolidays = false;
    private boolean pendingCalIndex = false;
    private boolean pendingCalIron = false;
    private boolean pendingCalMeal = false;
    private String lastHolidayCheckDate = "";
    private int indexGen = 0;
    private int ironGen = 0;
    private int mealGen = 0;

    private WidgetSnapshotStore.MarketViews markets = new WidgetSnapshotStore.MarketViews();

    private final Runnable indexTimerTask = new Runnable() {
        @Override
        public void run() {
            if (inForeground) triggerIndexFetch(false);
        }
    };
    private final Runnable ironTimerTask = new Runnable() {
        @Override
        public void run() {
            if (inForeground) triggerIronFetch(false);
        }
    };
    private final Runnable mealTimerTask = new Runnable() {
        @Override
        public void run() {
            if (inForeground) triggerMealFetch(false);
        }
    };

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);

        File baseDir = getFilesDir();
        BasisEngine.Engines engines = BasisEngine.Engines.get(baseDir);
        settingsFile = new File(baseDir, "widget_settings.json");
        settings = SettingsStore.load(settingsFile);
        indexEngine = engines.index;
        ironEngine = engines.iron;
        mealEngine = engines.meal;

        setContentView(buildRootView());
    }

    @Override
    protected void onResume() {
        super.onResume();
        inForeground = true;
        resumedActivity = this;
        resetMarketResults();
        triggerHolidaySync();
        triggerEnabledFetches(false);
    }

    @Override
    protected void onPause() {
        inForeground = false;
        manualRefreshActive = false;
        updateRefreshLabel();
        if (resumedActivity == this) resumedActivity = null;
        mainHandler.removeCallbacks(indexTimerTask);
        mainHandler.removeCallbacks(ironTimerTask);
        mainHandler.removeCallbacks(mealTimerTask);
        BasisWidgetProvider.scheduleNextAutoRefresh(this, WidgetSnapshotStore.load(getFilesDir()), true);
        super.onPause();
    }

    // Reject callbacks that started before a newer complete widget snapshot.
    private void resetMarketResults() {
        indexGen++;
        ironGen++;
        mealGen++;
        markets = new WidgetSnapshotStore.MarketViews();
    }

    static void onWidgetJobPublished() {
        if (resumedActivity == null) return;
        resumedActivity.resetMarketResults();
        resumedActivity.triggerEnabledFetches(false);
    }

    private int dp(float value) {
        return Math.round(TypedValue.applyDimension(
            TypedValue.COMPLEX_UNIT_DIP, value, getResources().getDisplayMetrics()));
    }

    private View buildRootView() {
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(COLOR_CANVAS);
        root.setFitsSystemWindows(true);

        root.addView(buildTitleBar(), new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, dp(48)));
        root.addView(makeDivider(COLOR_LINE));
        root.addView(buildTableHeader(), new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        root.addView(makeDivider(COLOR_LINE));

        ScrollView scroll = new ScrollView(this);
        scroll.setBackgroundColor(COLOR_SURFACE);
        scroll.setFillViewport(true);

        rowsPanel = new LinearLayout(this);
        rowsPanel.setOrientation(LinearLayout.VERTICAL);
        rowsPanel.setBackgroundColor(COLOR_SURFACE);

        TextView loading = new TextView(this);
        loading.setText("正在读取实时贴水行情…");
        loading.setTextColor(COLOR_INK_MUTED);
        loading.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f);
        loading.setGravity(Gravity.CENTER);
        loading.setPadding(dp(12), dp(36), dp(12), dp(36));
        rowsPanel.addView(loading, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        scroll.addView(rowsPanel, new ScrollView.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        root.addView(scroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f));
        return root;
    }

    private View buildTitleBar() {
        LinearLayout bar = new LinearLayout(this);
        bar.setOrientation(LinearLayout.HORIZONTAL);
        bar.setGravity(Gravity.CENTER_VERTICAL);
        bar.setBackgroundColor(COLOR_SIDEBAR);
        bar.setPadding(dp(10), 0, dp(8), 0);

        LinearLayout left = new LinearLayout(this);
        left.setOrientation(LinearLayout.HORIZONTAL);
        left.setGravity(Gravity.CENTER_VERTICAL);

        statusDot = new TextView(this);
        statusDot.setText("●");
        statusDot.setTextSize(TypedValue.COMPLEX_UNIT_SP, 9f);
        statusDot.setTextColor(COLOR_LINE_STRONG);
        LinearLayout.LayoutParams dotLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        dotLp.setMargins(0, 0, dp(5), dp(1));
        left.addView(statusDot, dotLp);

        TextView title = new TextView(this);
        title.setText("贴水看板");
        title.setTextSize(TypedValue.COMPLEX_UNIT_SP, 15f);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        title.setTextColor(COLOR_INK);
        title.setSingleLine(true);
        left.addView(title);

        TextView author = new TextView(this);
        author.setText("by 桃囍耶耶");
        author.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11.5f);
        author.setTextColor(COLOR_INK_MUTED);
        author.setSingleLine(true);
        LinearLayout.LayoutParams authLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        authLp.setMargins(dp(5), dp(1), 0, 0);
        left.addView(author, authLp);

        bar.addView(left, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        metaLabel = new TextView(this);
        metaLabel.setText("连接中");
        metaLabel.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12.5f);
        metaLabel.setTextColor(COLOR_INK_MUTED);
        metaLabel.setGravity(Gravity.CENTER);
        metaLabel.setSingleLine(true);
        metaLabel.setEllipsize(TextUtils.TruncateAt.END);
        LinearLayout.LayoutParams metaLp = new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        metaLp.setMargins(dp(4), dp(1), dp(4), 0);
        bar.addView(metaLabel, metaLp);

        TextView symBtn = makeBarButton("标的", new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                showSymbolPickerDialog();
            }
        });
        LinearLayout.LayoutParams btnLp1 = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        btnLp1.setMargins(0, 0, dp(6), 0);
        bar.addView(symBtn, btnLp1);

        refreshBtn = makeBarButton("刷新", new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                triggerManualRefresh();
            }
        });
        bar.addView(refreshBtn, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        return bar;
    }

    private TextView makeBarButton(String label, View.OnClickListener listener) {
        TextView btn = new TextView(this);
        btn.setText(label);
        btn.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f);
        btn.setTextColor(COLOR_INK_SECONDARY);
        btn.setGravity(Gravity.CENTER);
        btn.setPadding(dp(9), dp(5), dp(9), dp(5));
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(COLOR_SURFACE);
        bg.setCornerRadius(dp(5));
        bg.setStroke(dp(1), COLOR_LINE);
        btn.setBackground(bg);
        btn.setClickable(true);
        btn.setFocusable(true);
        btn.setOnClickListener(listener);
        return btn;
    }

    private View makeDivider(int color) {
        View line = new View(this);
        line.setBackgroundColor(color);
        line.setLayoutParams(new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, Math.max(1, dp(0.75f))));
        return line;
    }

    private View buildTableHeader() {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setBackgroundColor(COLOR_SUBTLE);
        row.setPadding(dp(8), dp(9), dp(8), dp(9));

        String[] labels = new String[] { "合约", "价格", "涨跌幅", "天数", "基差", "年化" };
        for (int i = 0; i < labels.length; i++) {
            TextView tv = new TextView(this);
            tv.setText(labels[i]);
            tv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f);
            tv.setTextColor(COLOR_INK_SECONDARY);
            tv.setTypeface(Typeface.DEFAULT_BOLD);
            tv.setSingleLine(true);
            tv.setGravity(i == 0 ? (Gravity.START | Gravity.CENTER_VERTICAL) : (Gravity.END | Gravity.CENTER_VERTICAL));
            row.addView(tv, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, COL_WEIGHTS[i]));
        }
        return row;
    }

    private void renderTable() {
        renderTable(false);
    }

    private void renderTable(boolean selectionChanged) {
        rowsPanel.removeAllViews();

        List<String> enabledIndex = getEnabledIndexSymbols();
        boolean hasIndexEnabled = !enabledIndex.isEmpty();
        boolean ironEnabled = isIronEnabled();
        boolean mealEnabled = isMealEnabled();

        List<TableGroup> allGroups = markets.groupsFor(settings.getEnabledSymbols());

        if (allGroups.isEmpty()) {
            TextView empty = new TextView(this);
            empty.setText("正在读取实时贴水行情…");
            empty.setTextColor(COLOR_INK_MUTED);
            empty.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f);
            empty.setGravity(Gravity.CENTER);
            empty.setPadding(dp(12), dp(36), dp(12), dp(36));
            rowsPanel.addView(empty, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
            updateTitleBarStatus(hasIndexEnabled, ironEnabled, mealEnabled);
            if (selectionChanged) publishWidgetSnapshot();
            return;
        }

        for (int gi = 0; gi < allGroups.size(); gi++) {
            TableGroup grp = allGroups.get(gi);
            if (gi > 0) rowsPanel.addView(makeDivider(COLOR_LINE));
            rowsPanel.addView(buildGroupHeaderRow(grp));
            rowsPanel.addView(makeDivider(COLOR_LINE));
            for (int ri = 0; ri < grp.rows.size(); ri++) {
                rowsPanel.addView(buildContractRow(grp, grp.rows.get(ri)));
                if (!(ri == grp.rows.size() - 1 && gi == allGroups.size() - 1)) {
                    rowsPanel.addView(makeDivider(COLOR_LINE));
                }
            }
        }

        updateTitleBarStatus(hasIndexEnabled, ironEnabled, mealEnabled);
        if (selectionChanged || allGroups.size() == settings.getEnabledSymbols().size()) publishWidgetSnapshot();
    }

    private void publishWidgetSnapshot() {
        WidgetSnapshotStore.WidgetSnapshot widgetSnap = WidgetSnapshotStore.buildSnapshot(
            settings.getEnabledSymbols(), markets.index, markets.iron, markets.meal);
        BasisWidgetProvider.pushSnapshot(this, widgetSnap);
    }

    private void updateTitleBarStatus(boolean hasIndexEnabled, boolean ironEnabled, boolean mealEnabled) {
        BasisSnapshotView activeIndex = (hasIndexEnabled && markets.index != null && !markets.index.groups.isEmpty())
            ? markets.index : null;
        DceSnapshotResult activeIron = (ironEnabled && markets.iron != null) ? markets.iron : null;
        DceSnapshotResult activeMeal = (mealEnabled && markets.meal != null) ? markets.meal : null;

        metaLabel.setText(TitleBarHelper.resolveTitleBarMeta(activeIndex, activeIron, activeMeal));

        boolean live = (activeIndex != null && activeIndex.isLive)
            || (activeIron != null && activeIron.isLive)
            || (activeMeal != null && activeMeal.isLive);
        boolean warn = (activeIndex != null && activeIndex.hasError)
            || (activeIron != null && activeIron.hasError)
            || (activeMeal != null && activeMeal.hasError);
        statusDot.setTextColor(warn ? COLOR_WARN : (live ? COLOR_DOWN : COLOR_LINE_STRONG));
    }

    private static int deltaColor(Double val) {
        if (val == null || Math.abs(val.doubleValue()) < 1e-9) return COLOR_INK;
        return val.doubleValue() > 0.0 ? COLOR_UP : COLOR_DOWN;
    }

    private View buildGroupHeaderRow(final TableGroup grp) {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setBackgroundColor(COLOR_ACCENT_SOFT);
        row.setPadding(dp(8), dp(10), dp(8), dp(10));
        row.setClickable(true);
        row.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                showDetailDialog(grp.name + " " + grp.code, grp.toolTipText);
            }
        });

        LinearLayout nameCol = new LinearLayout(this);
        nameCol.setOrientation(LinearLayout.HORIZONTAL);
        nameCol.setGravity(Gravity.START | Gravity.CENTER_VERTICAL);
        TextView nameTv = new TextView(this);
        nameTv.setText(grp.name);
        nameTv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14.5f);
        nameTv.setTypeface(Typeface.DEFAULT_BOLD);
        nameTv.setTextColor(COLOR_INK);
        nameTv.setSingleLine(true);
        nameCol.addView(nameTv);

        TextView codeTv = new TextView(this);
        codeTv.setText(" " + grp.code);
        codeTv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f);
        codeTv.setTextColor(COLOR_INK_SECONDARY);
        codeTv.setSingleLine(true);
        nameCol.addView(codeTv);

        row.addView(nameCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, COL_WEIGHTS[0]));
        row.addView(makeNumCell(grp.priceText, COLOR_INK, true),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, COL_WEIGHTS[1]));
        row.addView(makeNumCell(grp.changePctText, deltaColor(grp.changePctValue), false),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, COL_WEIGHTS[2]));

        TextView statusTv = new TextView(this);
        statusTv.setText(grp.statusOrTimeText == null ? "" : grp.statusOrTimeText);
        statusTv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12.5f);
        statusTv.setTextColor(grp.statusWarn ? COLOR_WARN : COLOR_INK_MUTED);
        statusTv.setGravity(Gravity.END | Gravity.CENTER_VERTICAL);
        statusTv.setSingleLine(true);
        statusTv.setFontFeatureSettings("tnum");
        row.addView(statusTv, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WRAP_CONTENT, COL_WEIGHTS[3] + COL_WEIGHTS[4] + COL_WEIGHTS[5]));

        return row;
    }

    private View buildContractRow(final TableGroup grp, final TableRowItem item) {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setBackgroundColor(COLOR_SURFACE);
        row.setPadding(dp(8), dp(11), dp(8), dp(11));
        row.setClickable(true);
        row.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                String body = item.toolTipText == null ? "" : item.toolTipText;
                if (item.annualToolTip != null && item.annualToolTip.contains("预估") && !body.contains("预估")) {
                    body = body.isEmpty() ? item.annualToolTip : (body + "\n" + item.annualToolTip);
                }
                showDetailDialog(grp.name + " · " + item.code, body);
            }
        });

        // Col 0: Contract code + optional blue badge + optional amber warn dot
        LinearLayout codeCol = new LinearLayout(this);
        codeCol.setOrientation(LinearLayout.HORIZONTAL);
        codeCol.setGravity(Gravity.START | Gravity.CENTER_VERTICAL);

        TextView codeTv = new TextView(this);
        codeTv.setText(item.code);
        codeTv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14f);
        codeTv.setSingleLine(true);
        codeTv.setFontFeatureSettings("tnum");
        if (item.highlightCode) {
            codeTv.setTextColor(Color.WHITE);
            codeTv.setTypeface(Typeface.DEFAULT_BOLD);
            codeTv.setPadding(dp(6), dp(2), dp(6), dp(2));
            GradientDrawable badgeBg = new GradientDrawable();
            badgeBg.setColor(COLOR_ACCENT);
            badgeBg.setCornerRadius(dp(4));
            codeTv.setBackground(badgeBg);
        } else {
            codeTv.setTextColor(COLOR_INK);
        }
        codeCol.addView(codeTv);

        if (item.showWarnDot) {
            View dot = new View(this);
            GradientDrawable dotBg = new GradientDrawable();
            dotBg.setShape(GradientDrawable.OVAL);
            dotBg.setColor(COLOR_WARN_DOT);
            dot.setBackground(dotBg);
            LinearLayout.LayoutParams dotLp = new LinearLayout.LayoutParams(dp(6), dp(6));
            dotLp.setMargins(dp(5), 0, 0, 0);
            codeCol.addView(dot, dotLp);
        }

        row.addView(codeCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, COL_WEIGHTS[0]));
        row.addView(makeNumCell(item.priceText, COLOR_INK, false),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, COL_WEIGHTS[1]));
        row.addView(makeNumCell(item.changePctText, deltaColor(item.changePctValue), false),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, COL_WEIGHTS[2]));
        row.addView(makeNumCell(item.daysText, COLOR_INK, false),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, COL_WEIGHTS[3]));
        row.addView(makeNumCell(item.basisText, COLOR_INK, true),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, COL_WEIGHTS[4]));

        LinearLayout annCol = new LinearLayout(this);
        annCol.setOrientation(LinearLayout.VERTICAL);
        annCol.setGravity(Gravity.END | Gravity.CENTER_VERTICAL);
        TextView annTv = makeNumCell(item.annualText, COLOR_INK, true);
        annCol.addView(annTv);
        if (item.nearDelivery) {
            TextView nearTv = new TextView(this);
            nearTv.setText("临近交割");
            nearTv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 10f);
            nearTv.setTextColor(COLOR_WARN);
            nearTv.setGravity(Gravity.END);
            nearTv.setSingleLine(true);
            annCol.addView(nearTv);
        }
        row.addView(annCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, COL_WEIGHTS[5]));

        return row;
    }

    private TextView makeNumCell(String text, int color, boolean bold) {
        TextView tv = new TextView(this);
        tv.setText(text == null ? "—" : text);
        tv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14.5f);
        tv.setTextColor(color);
        if (bold) tv.setTypeface(Typeface.DEFAULT_BOLD);
        tv.setGravity(Gravity.END | Gravity.CENTER_VERTICAL);
        tv.setSingleLine(true);
        tv.setFontFeatureSettings("tnum");
        return tv;
    }

    private void showDetailDialog(String title, String message) {
        if (message == null || message.trim().isEmpty()) return;
        new AlertDialog.Builder(this)
            .setTitle(title)
            .setMessage(message)
            .setPositiveButton("关闭", null)
            .show();
    }

    private void showSymbolPickerDialog() {
        final boolean[] checked = new boolean[BasisCatalog.ALL_SYMBOLS.length];
        for (int i = 0; i < BasisCatalog.ALL_SYMBOLS.length; i++) {
            checked[i] = settings.isSymbolEnabled(BasisCatalog.ALL_SYMBOLS[i]);
        }

        AlertDialog.Builder builder = new AlertDialog.Builder(this);
        builder.setTitle("显示标的");
        builder.setMultiChoiceItems(SYMBOL_LABELS, checked, new DialogInterface.OnMultiChoiceClickListener() {
            @Override
            public void onClick(DialogInterface dialog, int which, boolean isChecked) {
                if (!isChecked) {
                    int remaining = 0;
                    for (boolean b : checked) {
                        if (b) remaining++;
                    }
                    if (remaining == 0) {
                        checked[which] = true;
                        AlertDialog ad = (AlertDialog) dialog;
                        if (ad.getListView() != null) {
                            ad.getListView().setItemChecked(which, true);
                        }
                        Toast.makeText(MainActivity.this, "至少保留 1 个显示标的", Toast.LENGTH_SHORT).show();
                    }
                }
            }
        });
        builder.setPositiveButton("确定", new DialogInterface.OnClickListener() {
            @Override
            public void onClick(DialogInterface dialog, int which) {
                List<String> selected = new ArrayList<String>();
                for (int i = 0; i < BasisCatalog.ALL_SYMBOLS.length; i++) {
                    if (checked[i]) selected.add(BasisCatalog.ALL_SYMBOLS[i]);
                }
                applyEnabledSymbols(selected);
            }
        });
        builder.setNeutralButton("恢复默认", new DialogInterface.OnClickListener() {
            @Override
            public void onClick(DialogInterface dialog, int which) {
                applyEnabledSymbols(Arrays.asList(BasisCatalog.DEFAULT_SYMBOLS));
            }
        });
        builder.setNegativeButton("取消", null);
        builder.show();
    }

    private List<String> getEnabledIndexSymbols() {
        List<String> enabled = settings.getEnabledSymbols();
        List<String> result = new ArrayList<String>();
        for (String sym : enabled) {
            if (BasisCatalog.isIndexSymbol(sym)) result.add(sym);
        }
        return result;
    }

    private boolean isIronEnabled() {
        return settings.isSymbolEnabled("I");
    }

    private boolean isMealEnabled() {
        return settings.isSymbolEnabled("M");
    }

    private void updateRefreshLabel() {
        boolean busy = fetchingIndex || fetchingIron || fetchingMeal;
        if (!busy) {
            manualRefreshActive = false;
        }
        if (refreshBtn != null) {
            refreshBtn.setText(manualRefreshActive ? "刷新中" : "刷新");
        }
    }

    private void applyEnabledSymbols(List<String> nextRaw) {
        List<String> prevAll = settings.getEnabledSymbols();
        List<String> nextAll = BasisCatalog.normalizeEnabled(nextRaw);
        if (prevAll.equals(nextAll)) return;

        List<String> prevIndex = getEnabledIndexSymbols();
        boolean prevIron = isIronEnabled();
        boolean prevMeal = isMealEnabled();

        settings.setEnabledSymbols(nextAll);
        SettingsStore.save(settingsFile, settings);

        List<String> nextIndex = getEnabledIndexSymbols();
        boolean nextIron = isIronEnabled();
        boolean nextMeal = isMealEnabled();
        boolean indexChanged = !prevIndex.equals(nextIndex);

        if (nextIndex.isEmpty()) {
            if (!prevIndex.isEmpty()) {
                indexGen++;
                mainHandler.removeCallbacks(indexTimerTask);
                markets.index = null;
                pendingCalIndex = false;
                indexEngine.invalidateView();
            }
        } else if (indexChanged) {
            indexGen++;
            mainHandler.removeCallbacks(indexTimerTask);
            indexEngine.invalidateView();
        }

        if (prevIron && !nextIron) {
            ironGen++;
            mainHandler.removeCallbacks(ironTimerTask);
            markets.iron = null;
            pendingCalIron = false;
            ironEngine.invalidateView();
        } else if (!prevIron && nextIron) {
            ironGen++;
            mainHandler.removeCallbacks(ironTimerTask);
            ironEngine.invalidateView();
        }

        if (prevMeal && !nextMeal) {
            mealGen++;
            mainHandler.removeCallbacks(mealTimerTask);
            markets.meal = null;
            pendingCalMeal = false;
            mealEngine.invalidateView();
        } else if (!prevMeal && nextMeal) {
            mealGen++;
            mainHandler.removeCallbacks(mealTimerTask);
            mealEngine.invalidateView();
        }

        renderTable(true);

        if (inForeground) {
            if (indexChanged && !nextIndex.isEmpty()) triggerIndexFetch(false);
            if (!prevIron && nextIron) triggerIronFetch(false);
            if (!prevMeal && nextMeal) triggerMealFetch(false);
        }
    }

    private void triggerManualRefresh() {
        manualRefreshActive = true;
        checkHolidayDateRollover();
        triggerEnabledFetches(true);
        updateRefreshLabel();
    }

    private void triggerEnabledFetches(boolean manual) {
        if (!getEnabledIndexSymbols().isEmpty()) triggerIndexFetch(manual);
        if (isIronEnabled()) triggerIronFetch(manual);
        if (isMealEnabled()) triggerMealFetch(manual);
    }

    private void checkHolidayDateRollover() {
        String today = MarketCalendar.nowShanghai().formatDate();
        if (!today.equals(lastHolidayCheckDate)) {
            triggerHolidaySync();
        }
    }

    private void triggerHolidaySync() {
        final ShanghaiTime now = MarketCalendar.nowShanghai();
        lastHolidayCheckDate = now.formatDate();
        if (syncingHolidays || !inForeground) return;
        if (MarketCalendar.getYearsNeedingFetch(now, false).isEmpty()) return;

        syncingHolidays = true;
        BasisEngine.IO_POOL.execute(new Runnable() {
            @Override
            public void run() {
                boolean updated = false;
                try {
                    updated = HolidaySyncService.syncMissingYears(now, false);
                } catch (Exception ignored) {
                }
                final boolean didUpdate = updated;
                mainHandler.post(new Runnable() {
                    @Override
                    public void run() {
                        syncingHolidays = false;
                        if (didUpdate && inForeground) {
                            indexEngine.invalidateView();
                            ironEngine.invalidateView();
                            mealEngine.invalidateView();
                            if (!getEnabledIndexSymbols().isEmpty()) {
                                if (fetchingIndex) pendingCalIndex = true;
                                else triggerIndexFetch(false);
                            }
                            if (isIronEnabled()) {
                                if (fetchingIron) pendingCalIron = true;
                                else triggerIronFetch(false);
                            }
                            if (isMealEnabled()) {
                                if (fetchingMeal) pendingCalMeal = true;
                                else triggerMealFetch(false);
                            }
                        }
                    }
                });
            }
        });
    }

    private void triggerIndexFetch(final boolean manual) {
        if (!inForeground) return;
        checkHolidayDateRollover();
        final List<String> active = getEnabledIndexSymbols();
        if (active.isEmpty()) {
            mainHandler.removeCallbacks(indexTimerTask);
            markets.index = null;
            pendingCalIndex = false;
            updateRefreshLabel();
            return;
        }
        if (fetchingIndex) return;
        fetchingIndex = true;
        updateRefreshLabel();
        final int reqGen = indexGen;

        BasisEngine.IO_POOL.execute(new Runnable() {
            @Override
            public void run() {
                BasisSnapshotView view = null;
                try {
                    view = indexEngine.snapshot(manual, active);
                } catch (Exception ignored) {
                }
                final BasisSnapshotView result = view;
                mainHandler.post(new Runnable() {
                    @Override
                    public void run() {
                        fetchingIndex = false;
                        updateRefreshLabel();
                        if (!inForeground) return;
                        if (getEnabledIndexSymbols().isEmpty()) {
                            mainHandler.removeCallbacks(indexTimerTask);
                            markets.index = null;
                            pendingCalIndex = false;
                            return;
                        }
                        boolean changed = (reqGen != indexGen);
                        int nextMs = 15000;
                        if (result != null && !changed) {
                            markets.index = result;
                            renderTable();
                            nextMs = Math.max(500, result.nextRefreshMs);
                        }
                        if (changed || pendingCalIndex) {
                            pendingCalIndex = false;
                            triggerIndexFetch(false);
                        } else {
                            mainHandler.removeCallbacks(indexTimerTask);
                            mainHandler.postDelayed(indexTimerTask, nextMs);
                        }
                    }
                });
            }
        });
    }

    private void triggerIronFetch(final boolean manual) {
        if (!inForeground) return;
        checkHolidayDateRollover();
        if (!isIronEnabled()) {
            mainHandler.removeCallbacks(ironTimerTask);
            markets.iron = null;
            pendingCalIron = false;
            updateRefreshLabel();
            return;
        }
        if (fetchingIron) return;
        fetchingIron = true;
        updateRefreshLabel();
        final int reqGen = ironGen;

        BasisEngine.IO_POOL.execute(new Runnable() {
            @Override
            public void run() {
                DceSnapshotResult res = null;
                try {
                    res = ironEngine.snapshot(manual);
                } catch (Exception ignored) {
                }
                final DceSnapshotResult result = res;
                mainHandler.post(new Runnable() {
                    @Override
                    public void run() {
                        fetchingIron = false;
                        updateRefreshLabel();
                        if (!inForeground) return;
                        if (!isIronEnabled()) {
                            mainHandler.removeCallbacks(ironTimerTask);
                            markets.iron = null;
                            pendingCalIron = false;
                            return;
                        }
                        boolean changed = (reqGen != ironGen);
                        int nextMs = 15000;
                        if (result != null && !changed) {
                            markets.iron = result;
                            renderTable();
                            nextMs = Math.max(500, result.nextRefreshMs);
                        }
                        if (changed || pendingCalIron) {
                            pendingCalIron = false;
                            triggerIronFetch(false);
                        } else {
                            mainHandler.removeCallbacks(ironTimerTask);
                            mainHandler.postDelayed(ironTimerTask, nextMs);
                        }
                    }
                });
            }
        });
    }

    private void triggerMealFetch(final boolean manual) {
        if (!inForeground) return;
        checkHolidayDateRollover();
        if (!isMealEnabled()) {
            mainHandler.removeCallbacks(mealTimerTask);
            markets.meal = null;
            pendingCalMeal = false;
            updateRefreshLabel();
            return;
        }
        if (fetchingMeal) return;
        fetchingMeal = true;
        updateRefreshLabel();
        final int reqGen = mealGen;

        BasisEngine.IO_POOL.execute(new Runnable() {
            @Override
            public void run() {
                DceSnapshotResult res = null;
                try {
                    res = mealEngine.snapshot(manual);
                } catch (Exception ignored) {
                }
                final DceSnapshotResult result = res;
                mainHandler.post(new Runnable() {
                    @Override
                    public void run() {
                        fetchingMeal = false;
                        updateRefreshLabel();
                        if (!inForeground) return;
                        if (!isMealEnabled()) {
                            mainHandler.removeCallbacks(mealTimerTask);
                            markets.meal = null;
                            pendingCalMeal = false;
                            return;
                        }
                        boolean changed = (reqGen != mealGen);
                        int nextMs = 15000;
                        if (result != null && !changed) {
                            markets.meal = result;
                            renderTable();
                            nextMs = Math.max(500, result.nextRefreshMs);
                        }
                        if (changed || pendingCalMeal) {
                            pendingCalMeal = false;
                            triggerMealFetch(false);
                        } else {
                            mainHandler.removeCallbacks(mealTimerTask);
                            mainHandler.postDelayed(mealTimerTask, nextMs);
                        }
                    }
                });
            }
        });
    }
}
