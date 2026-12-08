package com.futuresbasis.widget;

import android.app.job.JobInfo;
import android.app.job.JobParameters;
import android.app.job.JobScheduler;
import android.app.job.JobService;
import android.content.ComponentName;
import android.content.Context;
import android.os.Handler;
import android.os.Looper;
import android.os.PersistableBundle;
import android.util.Log;

import java.util.concurrent.Future;

public final class WidgetRefreshJob extends JobService {
    private static final int JOB_ID_NOW = 1004;
    private static final int JOB_ID_AUTO = 1005;

    private final Handler main = new Handler(Looper.getMainLooper());
    private Future<?> worker;
    private JobParameters active;
    private boolean activeManual;

    static boolean schedule(Context context, boolean manual) {
        JobScheduler jobs = (JobScheduler) context.getSystemService(Context.JOB_SCHEDULER_SERVICE);
        if (jobs == null) return false;
        JobInfo pending = jobs.getPendingJob(JOB_ID_NOW);
        if (pending != null && (!manual || pending.getExtras().getBoolean("manual"))) return true;
        PersistableBundle extras = new PersistableBundle();
        extras.putBoolean("manual", manual);
        JobInfo.Builder job = new JobInfo.Builder(JOB_ID_NOW, new ComponentName(context, WidgetRefreshJob.class))
            .setExtras(extras)
            .setOverrideDeadline(0);
        return jobs.schedule(job.build()) == JobScheduler.RESULT_SUCCESS;
    }

    static void scheduleDelayed(Context context, long delayMs) {
        JobScheduler jobs = (JobScheduler) context.getSystemService(Context.JOB_SCHEDULER_SERVICE);
        if (jobs == null) return;
        long safeDelay = Math.max(60_000L, Math.min(30L * 60_000L, delayMs));
        PersistableBundle extras = new PersistableBundle();
        extras.putBoolean("manual", false);
        JobInfo.Builder job = new JobInfo.Builder(JOB_ID_AUTO, new ComponentName(context, WidgetRefreshJob.class))
            .setExtras(extras)
            .setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY)
            .setMinimumLatency(safeDelay)
            .setOverrideDeadline(safeDelay + 30_000L);
        try {
            jobs.schedule(job.build());
        } catch (Exception ignored) {
        }
    }

    static void cancelDelayed(Context context) {
        JobScheduler jobs = (JobScheduler) context.getSystemService(Context.JOB_SCHEDULER_SERVICE);
        if (jobs == null) return;
        try {
            jobs.cancel(JOB_ID_AUTO);
        } catch (Exception ignored) {
        }
    }

    @Override
    public boolean onStartJob(final JobParameters params) {
        final boolean manual = params.getExtras().getBoolean("manual");
        if (params.getJobId() == JOB_ID_AUTO) {
            if (!BasisWidgetProvider.hasWidgets(this)) {
                cancelDelayed(this);
                return false;
            }
            if (!BasisWidgetProvider.isScreenInteractive(this)) {
                final Context appCtx = getApplicationContext();
                main.post(() -> BasisWidgetProvider.scheduleNextAutoRefresh(
                    appCtx, WidgetSnapshotStore.load(appCtx.getFilesDir()), true));
                return false;
            }
        }

        if (active != null) {
            if (!manual || activeManual) {
                return false;
            }
            JobParameters prev = active;
            active = null;
            if (worker != null) worker.cancel(true);
            worker = null;
            jobFinished(prev, false);
        }

        active = params;
        activeManual = manual;
        final long revision = BasisWidgetProvider.revision();
        worker = BasisEngine.IO_POOL.submit(() -> {
            WidgetSnapshotStore.WidgetSnapshot result = null;
            try {
                result = WidgetSnapshotStore.refresh(getFilesDir(), manual);
            } catch (InterruptedException ex) {
                Thread.currentThread().interrupt();
            } catch (RuntimeException ex) {
                Log.w("BasisWidget", "小组件刷新失败", ex);
            }
            final WidgetSnapshotStore.WidgetSnapshot snapshot = result;
            main.post(() -> {
                if (active != params) return;
                WidgetSnapshotStore.WidgetSnapshot nextSnap = null;
                boolean published = false;
                try {
                    if (revision == BasisWidgetProvider.revision()) {
                        if (snapshot != null) {
                            BasisWidgetProvider.pushSnapshotWithoutSchedule(this, snapshot);
                            nextSnap = snapshot;
                            published = true;
                        } else {
                            WidgetSnapshotStore.WidgetSnapshot cached = WidgetSnapshotStore.load(getFilesDir());
                            cached.hasError = true;
                            cached.isLive = false;
                            cached.metaText = "刷新失败";
                            cached.nextRefreshMs = 60_000L;
                            BasisWidgetProvider.pushSnapshotWithoutSchedule(this, cached);
                            nextSnap = cached;
                        }
                    } else {
                        nextSnap = WidgetSnapshotStore.load(getFilesDir());
                    }
                } finally {
                    worker = null;
                    active = null;
                    activeManual = false;
                    jobFinished(params, false);
                }
                if (published) {
                    MainActivity.onWidgetJobPublished();
                }
                BasisWidgetProvider.scheduleNextAutoRefresh(
                    this, nextSnap != null ? nextSnap : WidgetSnapshotStore.load(getFilesDir()), true);
            });
        });
        return true;
    }

    @Override
    public boolean onStopJob(JobParameters params) {
        if (active != null && active.getJobId() == params.getJobId()) {
            active = null;
            activeManual = false;
            if (worker != null) worker.cancel(true);
            worker = null;
            return true;
        }
        return false;
    }
}
