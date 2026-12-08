package com.futuresbasis.widget;

import android.app.AlarmManager;
import android.app.PendingIntent;
import android.appwidget.AppWidgetManager;
import android.appwidget.AppWidgetProvider;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.graphics.Color;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.PowerManager;
import android.os.SystemClock;
import android.widget.RemoteViews;

import com.futuresbasis.widget.Models.MarketCalendar;
import com.futuresbasis.widget.Models.ShanghaiTime;
import com.futuresbasis.widget.WidgetSnapshotStore.WidgetRow;
import com.futuresbasis.widget.WidgetSnapshotStore.WidgetSnapshot;

public class BasisWidgetProvider extends AppWidgetProvider {

    public static final String ACTION_REFRESH = "com.futuresbasis.widget.ACTION_WIDGET_REFRESH";
    public static final String ACTION_AUTO_REFRESH = "com.futuresbasis.widget.ACTION_WIDGET_AUTO_REFRESH";

    private static final int REQ_OPEN = 1001;
    private static final int REQ_REFRESH = 1002;
    private static final int REQ_ROW_TEMPLATE = 1003;
    private static final int REQ_AUTO_REFRESH = 1005;

    private static final long AUTO_WINDOW_MS = 15_000L;
    private static final long RESCHEDULE_DEBOUNCE_MS = 25_000L;

    private static final int COLOR_LINE_STRONG = Color.parseColor("#C2BEB8");
    private static final int COLOR_DOWN = Color.parseColor("#128A46");
    private static final int COLOR_WARN = Color.parseColor("#B45309");

    // Only the main thread publishes (activity callbacks and job completion).
    private static long revision;
    private static long lastScheduledElapsedMs;
    private static long lastScheduledDelayMs;

    static long revision() { return revision; }

    @Override
    public void onReceive(Context context, Intent intent) {
        String action = intent != null ? intent.getAction() : null;
        if (ACTION_REFRESH.equals(action)) {
            triggerAsyncRefresh(context, true);
            return;
        }
        if (ACTION_AUTO_REFRESH.equals(action)) {
            handleAutoRefreshTick(context);
            return;
        }
        super.onReceive(context, intent);
    }

    @Override
    public void onEnabled(Context context) {
        super.onEnabled(context);
        WidgetSnapshot cached = WidgetSnapshotStore.load(context.getFilesDir());
        scheduleNextAutoRefresh(context, cached, true);
    }

    @Override
    public void onDisabled(Context context) {
        super.onDisabled(context);
        cancelAutoRefresh(context);
    }

    @Override
    public void onUpdate(Context context, AppWidgetManager appWidgetManager, int[] appWidgetIds) {
        WidgetSnapshot cached = WidgetSnapshotStore.load(context.getFilesDir());
        applyToWidgets(context, appWidgetManager, appWidgetIds, cached, false);
        scheduleNextAutoRefresh(context, cached, true);
        triggerAsyncRefresh(context, false);
    }

    @Override
    public void onAppWidgetOptionsChanged(Context context, AppWidgetManager appWidgetManager, int appWidgetId, Bundle newOptions) {
        super.onAppWidgetOptionsChanged(context, appWidgetManager, appWidgetId, newOptions);
        WidgetSnapshot cached = WidgetSnapshotStore.load(context.getFilesDir());
        RemoteViews rv = buildRemoteViews(context, appWidgetManager, appWidgetId, newOptions, cached, false);
        appWidgetManager.updateAppWidget(appWidgetId, rv);
        appWidgetManager.notifyAppWidgetViewDataChanged(new int[] { appWidgetId }, R.id.widget_list);
    }

    static boolean hasWidgets(Context context) {
        if (context == null) return false;
        try {
            Context appCtx = context.getApplicationContext();
            AppWidgetManager mgr = AppWidgetManager.getInstance(appCtx);
            int[] ids = mgr.getAppWidgetIds(new ComponentName(appCtx, BasisWidgetProvider.class));
            return ids != null && ids.length > 0;
        } catch (Exception ignored) {
            return false;
        }
    }

    static boolean isScreenInteractive(Context context) {
        if (context == null) return true;
        try {
            PowerManager pm = (PowerManager) context.getApplicationContext().getSystemService(Context.POWER_SERVICE);
            return pm == null || pm.isInteractive();
        } catch (Exception ignored) {
            return true;
        }
    }

    private static PendingIntent buildAutoRefreshPendingIntent(Context appCtx) {
        int flags = PendingIntent.FLAG_UPDATE_CURRENT;
        if (Build.VERSION.SDK_INT >= 23) {
            flags |= PendingIntent.FLAG_IMMUTABLE;
        }
        Intent intent = new Intent(appCtx, BasisWidgetProvider.class);
        intent.setAction(ACTION_AUTO_REFRESH);
        return PendingIntent.getBroadcast(appCtx, REQ_AUTO_REFRESH, intent, flags);
    }

    static void scheduleNextAutoRefresh(Context context, WidgetSnapshot snap, boolean force) {
        if (context == null) return;
        Context appCtx = context.getApplicationContext();
        if (!hasWidgets(appCtx)) {
            cancelAutoRefresh(appCtx);
            return;
        }

        long delayMs = WidgetSnapshotStore.resolveAutoDelayMs(snap);
        long nowElapsed = SystemClock.elapsedRealtime();
        if (!force
            && lastScheduledElapsedMs > 0L
            && (nowElapsed - lastScheduledElapsedMs) < RESCHEDULE_DEBOUNCE_MS
            && delayMs == lastScheduledDelayMs) {
            return;
        }
        lastScheduledElapsedMs = nowElapsed;
        lastScheduledDelayMs = delayMs;

        try {
            AlarmManager am = (AlarmManager) appCtx.getSystemService(Context.ALARM_SERVICE);
            if (am != null) {
                PendingIntent pi = buildAutoRefreshPendingIntent(appCtx);
                am.setWindow(AlarmManager.ELAPSED_REALTIME, nowElapsed + delayMs, AUTO_WINDOW_MS, pi);
            }
        } catch (Exception ignored) {
        }

        WidgetRefreshJob.scheduleDelayed(appCtx, delayMs + AUTO_WINDOW_MS + 5_000L);
    }

    static void cancelAutoRefresh(Context context) {
        if (context == null) return;
        Context appCtx = context.getApplicationContext();
        lastScheduledElapsedMs = 0L;
        lastScheduledDelayMs = 0L;
        try {
            AlarmManager am = (AlarmManager) appCtx.getSystemService(Context.ALARM_SERVICE);
            if (am != null) {
                am.cancel(buildAutoRefreshPendingIntent(appCtx));
            }
        } catch (Exception ignored) {
        }
        WidgetRefreshJob.cancelDelayed(appCtx);
    }

    private static void handleAutoRefreshTick(Context context) {
        Context appCtx = context.getApplicationContext();
        if (!hasWidgets(appCtx)) {
            cancelAutoRefresh(appCtx);
            return;
        }
        WidgetSnapshot cached = WidgetSnapshotStore.load(appCtx.getFilesDir());
        if (!isScreenInteractive(appCtx)) {
            // 息屏时不联网，重设 ELAPSED_REALTIME 闹钟，等亮屏唤醒后立刻补刷
            scheduleNextAutoRefresh(appCtx, cached, true);
            return;
        }
        // 先续订下一轮作为兜底，待本次刷新完成后再按最新行情状态重算间隔
        scheduleNextAutoRefresh(appCtx, cached, true);
        triggerAsyncRefresh(appCtx, false);
    }

    static void onUserPresent(Context context) {
        if (context == null) return;
        Context appCtx = context.getApplicationContext();
        if (!hasWidgets(appCtx)) {
            cancelAutoRefresh(appCtx);
            return;
        }
        WidgetSnapshot cached = WidgetSnapshotStore.load(appCtx.getFilesDir());
        ShanghaiTime now = MarketCalendar.nowShanghai();
        ShanghaiTime lastDt = ShanghaiTime.parseTimestamp(cached.updatedAt);
        double ageSec = (lastDt != null) ? ShanghaiTime.diffSeconds(now, lastDt) : Double.MAX_VALUE;
        double minStaleSec = (cached.isLive || cached.hasError)
            ? 25.0
            : Math.max(60.0, WidgetSnapshotStore.resolveAutoDelayMs(cached) / 1000.0);

        if (ageSec < 0.0 || ageSec >= minStaleSec) {
            scheduleNextAutoRefresh(appCtx, cached, true);
            triggerAsyncRefresh(appCtx, false);
        } else {
            scheduleNextAutoRefresh(appCtx, cached, false);
        }
    }

    private static void triggerAsyncRefresh(final Context context, final boolean manual) {
        final Context appCtx = context.getApplicationContext();
        final AppWidgetManager mgr = AppWidgetManager.getInstance(appCtx);
        final int[] ids = mgr.getAppWidgetIds(new ComponentName(appCtx, BasisWidgetProvider.class));
        if (ids == null || ids.length == 0) {
            cancelAutoRefresh(appCtx);
            return;
        }

        if (manual) {
            WidgetSnapshot cached = WidgetSnapshotStore.load(appCtx.getFilesDir());
            applyToWidgets(appCtx, mgr, ids, cached, true);
        }

        if (!WidgetRefreshJob.schedule(appCtx, manual) && manual) {
            applyToWidgets(appCtx, mgr, ids, WidgetSnapshotStore.load(appCtx.getFilesDir()), false);
        }
    }

    public static void pushSnapshot(Context context, WidgetSnapshot snap) {
        pushSnapshotInternal(context, snap, true, false);
    }

    static void pushSnapshotWithoutSchedule(Context context, WidgetSnapshot snap) {
        pushSnapshotInternal(context, snap, false, false);
    }

    private static void pushSnapshotInternal(
        Context context,
        WidgetSnapshot snap,
        boolean scheduleAuto,
        boolean forceSchedule
    ) {
        if (context == null || snap == null) return;
        Context appCtx = context.getApplicationContext();
        revision++;
        WidgetSnapshotStore.save(appCtx.getFilesDir(), snap);
        try {
            AppWidgetManager mgr = AppWidgetManager.getInstance(appCtx);
            int[] ids = mgr.getAppWidgetIds(new ComponentName(appCtx, BasisWidgetProvider.class));
            if (ids == null || ids.length == 0) {
                cancelAutoRefresh(appCtx);
                return;
            }
            applyToWidgets(appCtx, mgr, ids, snap, false);
            mgr.notifyAppWidgetViewDataChanged(ids, R.id.widget_list);
            if (scheduleAuto) {
                scheduleNextAutoRefresh(appCtx, snap, forceSchedule);
            }
        } catch (Exception ignored) {
        }
    }

    private static void applyToWidgets(
        Context context,
        AppWidgetManager mgr,
        int[] appWidgetIds,
        WidgetSnapshot snap,
        boolean refreshing
    ) {
        if (appWidgetIds == null || appWidgetIds.length == 0) return;
        for (int widgetId : appWidgetIds) {
            Bundle opts = mgr.getAppWidgetOptions(widgetId);
            RemoteViews rv = buildRemoteViews(context, mgr, widgetId, opts, snap, refreshing);
            mgr.updateAppWidget(widgetId, rv);
        }
    }

    private static boolean shouldUseExactFit(Context context, Bundle opts, WidgetSnapshot snap) {
        if (snap == null || snap.rows.isEmpty() || opts == null) return false;
        int availHeightDp = opts.getInt(AppWidgetManager.OPTION_APPWIDGET_MIN_HEIGHT, 0);
        if (availHeightDp <= 0) return false;

        float fontScale = 1.0f;
        try {
            fontScale = context.getResources().getConfiguration().fontScale;
            if (fontScale < 0.85f) fontScale = 0.85f;
            if (fontScale > 1.5f) return false;
        } catch (Exception ignored) {
        }

        int nearCount = 0;
        for (WidgetRow r : snap.rows) {
            if (r.type == WidgetSnapshotStore.TYPE_CONTRACT && r.nearDelivery) nearCount++;
        }
        double chromeDp = 50.0 + 28.0 * fontScale;
        double rowDp = 15.0 + 17.5 * fontScale;
        double estimatedDp = chromeDp + snap.rows.size() * rowDp + nearCount * (13.0 * fontScale);
        return (estimatedDp + 12.0) <= availHeightDp;
    }

    private static RemoteViews buildRemoteViews(
        Context context,
        AppWidgetManager mgr,
        int widgetId,
        Bundle opts,
        WidgetSnapshot snap,
        boolean refreshing
    ) {
        boolean exactFit = shouldUseExactFit(context, opts, snap);
        RemoteViews rv = new RemoteViews(
            context.getPackageName(),
            exactFit ? R.layout.widget_basis_fit : R.layout.widget_basis
        );

        int dotColor = (snap != null && snap.hasError)
            ? COLOR_WARN
            : ((snap != null && snap.isLive) ? COLOR_DOWN : COLOR_LINE_STRONG);
        rv.setTextColor(R.id.widget_status_dot, dotColor);
        rv.setTextViewText(R.id.widget_meta, (snap != null && snap.metaText != null && !snap.metaText.isEmpty())
            ? snap.metaText : "连接中");
        rv.setTextViewText(R.id.widget_refresh_btn, refreshing ? "刷新中" : "刷新");

        int immutableFlags = PendingIntent.FLAG_UPDATE_CURRENT;
        if (Build.VERSION.SDK_INT >= 23) {
            immutableFlags |= PendingIntent.FLAG_IMMUTABLE;
        }

        Intent refreshIntent = new Intent(context, BasisWidgetProvider.class);
        refreshIntent.setAction(ACTION_REFRESH);
        PendingIntent refreshPi = PendingIntent.getBroadcast(context, REQ_REFRESH, refreshIntent, immutableFlags);
        rv.setOnClickPendingIntent(R.id.widget_refresh_btn, refreshPi);

        Intent openIntent = new Intent(context, MainActivity.class);
        openIntent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TOP);
        PendingIntent openPi = PendingIntent.getActivity(context, REQ_OPEN, openIntent, immutableFlags);
        rv.setOnClickPendingIntent(R.id.widget_title_bar, openPi);

        if (exactFit) {
            // 卡片高度严格贴合最后一行下沿，无底部多余白边
            rv.removeAllViews(R.id.widget_rows_container);
            rv.setOnClickPendingIntent(R.id.widget_rows_container, openPi);
            for (int i = 0; i < snap.rows.size(); i++) {
                if (i > 0) {
                    rv.addView(R.id.widget_rows_container, new RemoteViews(context.getPackageName(), R.layout.widget_divider));
                }
                RemoteViews rowRv = BasisWidgetService.createRowRemoteViews(context, snap.rows.get(i), false);
                rv.addView(R.id.widget_rows_container, rowRv);
            }
        } else {
            // 高度不足以展示全部标的时自动启用可滚动 ListView
            Intent svcIntent = new Intent(context, BasisWidgetService.class);
            svcIntent.putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, widgetId);
            svcIntent.setData(Uri.parse(svcIntent.toUri(Intent.URI_INTENT_SCHEME)));
            rv.setRemoteAdapter(R.id.widget_list, svcIntent);
            rv.setEmptyView(R.id.widget_list, R.id.widget_empty);
            rv.setOnClickPendingIntent(R.id.widget_empty, openPi);

            int templateFlags = PendingIntent.FLAG_UPDATE_CURRENT;
            if (Build.VERSION.SDK_INT >= 31) {
                templateFlags |= PendingIntent.FLAG_MUTABLE;
            }
            Intent templateIntent = new Intent(context, MainActivity.class);
            templateIntent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TOP);
            PendingIntent rowPi = PendingIntent.getActivity(context, REQ_ROW_TEMPLATE, templateIntent, templateFlags);
            rv.setPendingIntentTemplate(R.id.widget_list, rowPi);
        }

        return rv;
    }
}
