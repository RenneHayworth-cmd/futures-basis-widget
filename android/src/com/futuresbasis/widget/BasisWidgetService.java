package com.futuresbasis.widget;

import android.content.Context;
import android.content.Intent;
import android.graphics.Color;
import android.view.View;
import android.widget.RemoteViews;
import android.widget.RemoteViewsService;

import com.futuresbasis.widget.WidgetSnapshotStore.WidgetRow;
import com.futuresbasis.widget.WidgetSnapshotStore.WidgetSnapshot;

import java.util.ArrayList;
import java.util.List;

public class BasisWidgetService extends RemoteViewsService {

    private static final int COLOR_INK = Color.parseColor("#1F2937");
    private static final int COLOR_INK_MUTED = Color.parseColor("#525866");
    private static final int COLOR_UP = Color.parseColor("#BE123C");
    private static final int COLOR_DOWN = Color.parseColor("#128A46");
    private static final int COLOR_WARN = Color.parseColor("#B45309");

    static RemoteViews createRowRemoteViews(Context context, WidgetRow row, boolean attachFillIn) {
        if (row.type == WidgetSnapshotStore.TYPE_GROUP) {
            RemoteViews rv = new RemoteViews(context.getPackageName(), R.layout.widget_group_row);
            rv.setTextViewText(R.id.wg_name, row.name);
            rv.setTextViewText(R.id.wg_code, " " + row.code);
            rv.setTextViewText(R.id.wg_price, row.priceText);
            rv.setTextViewText(R.id.wg_pct, row.changePctText);
            rv.setTextColor(R.id.wg_pct, colorForSign(row.changeSign));
            rv.setTextViewText(R.id.wg_status, row.statusOrTimeText);
            rv.setTextColor(R.id.wg_status, row.statusWarn ? COLOR_WARN : COLOR_INK_MUTED);
            if (attachFillIn) {
                rv.setOnClickFillInIntent(R.id.widget_group_row_root, new Intent());
            }
            return rv;
        }

        RemoteViews rv = new RemoteViews(context.getPackageName(), R.layout.widget_contract_row);
        if (row.highlightCode) {
            rv.setViewVisibility(R.id.wc_code_badge, View.VISIBLE);
            rv.setViewVisibility(R.id.wc_code_plain, View.GONE);
            rv.setTextViewText(R.id.wc_code_badge, row.code);
        } else {
            rv.setViewVisibility(R.id.wc_code_badge, View.GONE);
            rv.setViewVisibility(R.id.wc_code_plain, View.VISIBLE);
            rv.setTextViewText(R.id.wc_code_plain, row.code);
        }
        rv.setViewVisibility(R.id.wc_warn_dot, row.showWarnDot ? View.VISIBLE : View.GONE);
        rv.setTextViewText(R.id.wc_price, row.priceText);
        rv.setTextViewText(R.id.wc_pct, row.changePctText);
        rv.setTextColor(R.id.wc_pct, colorForSign(row.changeSign));
        rv.setTextViewText(R.id.wc_days, row.daysText);
        rv.setTextViewText(R.id.wc_basis, row.basisText);
        rv.setTextViewText(R.id.wc_annual, row.annualText);
        rv.setViewVisibility(R.id.wc_near, row.nearDelivery ? View.VISIBLE : View.GONE);
        if (attachFillIn) {
            rv.setOnClickFillInIntent(R.id.widget_contract_row_root, new Intent());
        }
        return rv;
    }

    private static int colorForSign(int sign) {
        if (sign > 0) return COLOR_UP;
        if (sign < 0) return COLOR_DOWN;
        return COLOR_INK;
    }

    @Override
    public RemoteViewsFactory onGetViewFactory(Intent intent) {
        return new BasisRemoteViewsFactory(getApplicationContext());
    }

    private static final class BasisRemoteViewsFactory implements RemoteViewsFactory {
        private final Context context;
        private List<WidgetRow> rows = new ArrayList<WidgetRow>();

        BasisRemoteViewsFactory(Context context) {
            this.context = context;
        }

        @Override
        public void onCreate() {
            reloadFromCache();
        }

        @Override
        public void onDataSetChanged() {
            reloadFromCache();
        }

        private void reloadFromCache() {
            WidgetSnapshot snap = WidgetSnapshotStore.load(context.getFilesDir());
            rows = new ArrayList<WidgetRow>(snap.rows);
        }

        @Override
        public void onDestroy() {
            rows.clear();
        }

        @Override
        public int getCount() {
            return rows.size();
        }

        @Override
        public RemoteViews getViewAt(int position) {
            if (position < 0 || position >= rows.size()) {
                return new RemoteViews(context.getPackageName(), R.layout.widget_contract_row);
            }
            return createRowRemoteViews(context, rows.get(position), true);
        }

        @Override
        public RemoteViews getLoadingView() {
            return null;
        }

        @Override
        public int getViewTypeCount() {
            return 2;
        }

        @Override
        public long getItemId(int position) {
            return position;
        }

        @Override
        public boolean hasStableIds() {
            return false;
        }
    }
}
