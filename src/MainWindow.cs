using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WpfBrush = System.Windows.Media.Brush;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfFontFamily = System.Windows.Media.FontFamily;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfVerticalAlignment = System.Windows.VerticalAlignment;

namespace BasisWidget
{
    public sealed class MainWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        private static readonly WpfBrush BrushCanvas = FrozenBrush(0xF5, 0xF5, 0xF4);
        private static readonly WpfBrush BrushSurface = FrozenBrush(0xFA, 0xFA, 0xF9);
        private static readonly WpfBrush BrushSubtle = FrozenBrush(0xEA, 0xE8, 0xE4);
        private static readonly WpfBrush BrushSidebar = FrozenBrush(0xF3, 0xF2, 0xF1);
        private static readonly WpfBrush BrushLine = FrozenBrush(0xDC, 0xD9, 0xD4);
        private static readonly WpfBrush BrushLineStrong = FrozenBrush(0xC2, 0xBE, 0xB8);
        private static readonly WpfBrush BrushAccent = FrozenBrush(0x25, 0x63, 0xEB);
        private static readonly WpfBrush BrushAccentSoft = FrozenBrush(0xE2, 0xEC, 0xFD);
        private static readonly WpfBrush BrushAccentBorder = FrozenBrush(0x93, 0xC5, 0xFD);
        private static readonly WpfBrush BrushAccentDark = FrozenBrush(0x1D, 0x4E, 0xD8);
        private static readonly WpfBrush BrushInk = FrozenBrush(0x1F, 0x29, 0x37);
        private static readonly WpfBrush BrushInkSecondary = FrozenBrush(0x37, 0x41, 0x51);
        private static readonly WpfBrush BrushInkMuted = FrozenBrush(0x52, 0x58, 0x66);
        private static readonly WpfBrush BrushUp = FrozenBrush(0xBE, 0x12, 0x3C);
        private static readonly WpfBrush BrushDown = FrozenBrush(0x16, 0x65, 0x34);
        private static readonly WpfBrush BrushWarn = FrozenBrush(0xB4, 0x53, 0x09);
        private static readonly WpfBrush BrushWarnDot = FrozenBrush(0xD9, 0x77, 0x06);
        private static readonly WpfBrush BrushCloseHoverBg = FrozenBrush(0xFE, 0xE2, 0xE2);
        private static readonly WpfFontFamily FontMain = new WpfFontFamily("Segoe UI, Microsoft YaHei UI");

        private const double WindowWidth = 442.0;
        private const double TitleBarHeight = 33.0;
        private static readonly double[] ColWidths = new double[] { 106, 70, 68, 48, 68, 80 };

        private readonly WidgetSettings _settings;
        private readonly DockController _dock;
        private readonly IndexBasisEngine _indexEngine;
        private readonly IronBasisEngine _ironEngine;

        private TextBlock _statusDot;
        private TextBlock _metaLabel;
        private Border _refreshBtn;
        private TextBlock _refreshBtnText;
        private Border _pinBtn;
        private TextBlock _pinBtnText;
        private StackPanel _rowsPanel;
        private Grid _peekOverlay;

        private NotifyIcon _trayIcon;
        private ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _miPin;
        private ToolStripMenuItem _miTop;
        private readonly List<Tuple<double, ToolStripMenuItem>> _opacityItems = new List<Tuple<double, ToolStripMenuItem>>();

        private DispatcherTimer _hoverTimer;
        private DispatcherTimer _indexTimer;
        private DispatcherTimer _ironTimer;

        private bool _dragging = false;
        private System.Windows.Point _dragStartMouse;
        private double _dragStartLeft;
        private double _dragStartTop;
        private bool _exiting = false;
        private bool _fetchingIndex = false;
        private bool _fetchingIron = false;
        private long _lastRevealRefreshTick = -999999;

        private BasisSnapshotView _lastIndexView;
        private TableGroup _lastIronGroup;
        private bool _lastIronLive;

        public MainWindow()
        {
            _settings = SettingsStore.Load();
            _dock = new DockController(_settings.GetDockEdge(), _settings.Pinned);
            _indexEngine = new IndexBasisEngine(Path.Combine(AppPaths.CacheDir, "index_basis_native.json"));
            _ironEngine = new IronBasisEngine(Path.Combine(AppPaths.CacheDir, "iron_basis_native.json"));

            Title = "贴水看板";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = _settings.AlwaysOnTop;
            Opacity = _settings.Opacity;
            Background = BrushCanvas;
            Width = WindowWidth;
            Height = 492;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            RenderOptions.SetClearTypeHint(this, ClearTypeHint.Enabled);

            BuildUi();
            BuildTray();

            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
            Closing += OnWindowClosing;

            _hoverTimer = new DispatcherTimer();
            _hoverTimer.Interval = TimeSpan.FromMilliseconds(80);
            _hoverTimer.Tick += OnHoverTick;
            _hoverTimer.Start();

            _indexTimer = new DispatcherTimer();
            _indexTimer.Tick += delegate { _indexTimer.Stop(); TriggerIndexFetch(false); };

            _ironTimer = new DispatcherTimer();
            _ironTimer.Tick += delegate { _ironTimer.Stop(); TriggerIronFetch(false); };
        }

        private static WpfBrush FrozenBrush(byte r, byte g, byte b)
        {
            SolidColorBrush brush = new SolidColorBrush(WpfColor.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW);
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            ApplyDpiTextOptions();
            InitGeometry();
            TriggerIndexFetch(false);
            TriggerIronFetch(false);
        }

        private void ApplyDpiTextOptions()
        {
            double scale = 1.0;
            PresentationSource src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null)
            {
                scale = src.CompositionTarget.TransformToDevice.M11;
            }
            // 125% 以上高分屏用 Ideal 获得平滑锐利的 DirectWrite 字形；100% 标准屏用 Display 对齐像素网格
            TextOptions.SetTextFormattingMode(this, scale >= 1.20 ? TextFormattingMode.Ideal : TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            RenderOptions.SetClearTypeHint(this, ClearTypeHint.Enabled);
        }

        private void InitGeometry()
        {
            List<Rect> screens = DockController.GetAllScreenWorkAreasDip(this);
            Rect screen = screens[0];
            Rect raw;
            if (_settings.X.HasValue && _settings.Y.HasValue)
            {
                raw = new Rect(_settings.X.Value, _settings.Y.Value, Width, Height);
                screen = DockController.FindScreenForRect(raw, screens);
            }
            else
            {
                raw = new Rect(screen.Right - Width, screen.Top + Math.Max(24.0, (screen.Height - Height) / 2.0), Width, Height);
            }
            Rect shown = DockController.ComputeShownRect(raw, screen, _dock.Edge);
            _dock.SetShownRect(shown);
            Left = shown.Left;
            Top = shown.Top;
        }

        private void BuildUi()
        {
            Grid outer = new Grid();

            Border frame = new Border();
            frame.Background = BrushCanvas;
            frame.BorderBrush = BrushLineStrong;
            frame.BorderThickness = new Thickness(1);
            outer.Children.Add(frame);

            DockPanel dock = new DockPanel();
            dock.LastChildFill = true;
            frame.Child = dock;

            // 顶部 32px 原生拖拽标题栏
            Border titleBar = BuildTitleBar();
            DockPanel.SetDock(titleBar, Dock.Top);
            dock.Children.Add(titleBar);

            // 表头
            Border headerRow = BuildTableHeader();
            DockPanel.SetDock(headerRow, Dock.Top);
            dock.Children.Add(headerRow);

            // 行容器（显式开启 ClearTypeHint 并设不透明背景，避免 ScrollViewer 降级为灰度抗锯齿）
            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sv.Background = BrushSurface;
            RenderOptions.SetClearTypeHint(sv, ClearTypeHint.Enabled);
            TextOptions.SetTextRenderingMode(sv, TextRenderingMode.ClearType);

            _rowsPanel = new StackPanel();
            _rowsPanel.Orientation = WpfOrientation.Vertical;
            _rowsPanel.Background = BrushSurface;
            RenderOptions.SetClearTypeHint(_rowsPanel, ClearTypeHint.Enabled);
            sv.Content = _rowsPanel;
            dock.Children.Add(sv);

            // 初始占位提示
            TextBlock loading = new TextBlock();
            loading.Text = "正在读取实时贴水行情…";
            loading.Foreground = BrushInkMuted;
            loading.FontFamily = FontMain;
            loading.FontSize = 12.5;
            loading.HorizontalAlignment = WpfHorizontalAlignment.Center;
            loading.Margin = new Thickness(0, 32, 0, 32);
            _rowsPanel.Children.Add(loading);

            // 贴边隐藏时的 6px 蓝色定位条覆盖层
            _peekOverlay = new Grid();
            _peekOverlay.IsHitTestVisible = false;
            _peekOverlay.Visibility = Visibility.Collapsed;
            outer.Children.Add(_peekOverlay);

            Content = outer;
        }

        private Border BuildTitleBar()
        {
            Border bar = new Border();
            bar.Height = TitleBarHeight;
            bar.Background = BrushSidebar;
            bar.BorderBrush = BrushLine;
            bar.BorderThickness = new Thickness(0, 0, 0, 1);
            bar.Padding = new Thickness(10, 0, 6, 0);

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.Child = g;

            StackPanel left = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = WpfVerticalAlignment.Center };
            _statusDot = new TextBlock
            {
                Text = "●",
                FontSize = 9,
                Foreground = BrushLineStrong,
                VerticalAlignment = WpfVerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 1)
            };
            TextBlock title = new TextBlock
            {
                Text = "贴水看板",
                FontFamily = FontMain,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushInk,
                VerticalAlignment = WpfVerticalAlignment.Center
            };
            _metaLabel = new TextBlock
            {
                Text = "连接中",
                FontFamily = FontMain,
                FontSize = 11,
                Foreground = BrushInkMuted,
                VerticalAlignment = WpfVerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            left.Children.Add(_statusDot);
            left.Children.Add(title);
            left.Children.Add(_metaLabel);
            Grid.SetColumn(left, 0);
            g.Children.Add(left);

            StackPanel right = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = WpfVerticalAlignment.Center };
            _refreshBtn = MakeBarButton("刷新", "立即刷新股指与铁矿石贴水", out _refreshBtnText, delegate { TriggerManualRefresh(); });
            _pinBtn = MakeBarButton(_settings.Pinned ? "已钉" : "钉住", "钉住时贴边不自动隐藏", out _pinBtnText, delegate { TogglePinned(!_settings.Pinned); });
            UpdatePinButtonStyle();

            TextBlock closeTxt;
            Border closeBtn = MakeBarButton("×", "隐藏到系统托盘", out closeTxt, delegate { Hide(); }, true);
            closeTxt.FontSize = 15;
            closeTxt.FontWeight = FontWeights.SemiBold;
            closeBtn.Padding = new Thickness(7, 0, 7, 2);

            right.Children.Add(_refreshBtn);
            right.Children.Add(_pinBtn);
            right.Children.Add(closeBtn);
            Grid.SetColumn(right, 1);
            g.Children.Add(right);

            bar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs ev)
            {
                if (ev.OriginalSource is DependencyObject && IsInsideButton((DependencyObject)ev.OriginalSource)) return;
                _dragging = true;
                _dragStartMouse = PointToScreen(ev.GetPosition(this));
                _dragStartLeft = Left;
                _dragStartTop = Top;
                _dock.OnDragStart(this, SetPeekVisual);
                bar.CaptureMouse();
                ev.Handled = true;
            };
            bar.MouseMove += delegate(object s, System.Windows.Input.MouseEventArgs ev)
            {
                if (!_dragging) return;
                System.Windows.Point cur = PointToScreen(ev.GetPosition(this));
                PresentationSource src = PresentationSource.FromVisual(this);
                double scaleX = 1.0, scaleY = 1.0;
                if (src != null && src.CompositionTarget != null)
                {
                    scaleX = src.CompositionTarget.TransformFromDevice.M11;
                    scaleY = src.CompositionTarget.TransformFromDevice.M22;
                }
                double nextL = _dragStartLeft + (cur.X - _dragStartMouse.X) * scaleX;
                double nextT = _dragStartTop + (cur.Y - _dragStartMouse.Y) * scaleY;
                _dock.OnDragMove(this, nextL, nextT);
            };
            bar.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs ev)
            {
                if (!_dragging) return;
                _dragging = false;
                bar.ReleaseMouseCapture();
                Rect target = _dock.OnDragEnd(this, SetPeekVisual);
                _settings.SetDockEdge(_dock.Edge);
                _settings.X = target.Left;
                _settings.Y = target.Top;
                SettingsStore.Save(_settings);
                ev.Handled = true;
            };
            bar.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs ev)
            {
                System.Windows.Point screenPt = PointToScreen(ev.GetPosition(this));
                _trayMenu.Show((int)screenPt.X, (int)screenPt.Y);
                ev.Handled = true;
            };
            return bar;
        }

        private bool IsInsideButton(DependencyObject obj)
        {
            DependencyObject cur = obj;
            while (cur != null)
            {
                if (cur == _refreshBtn || cur == _pinBtn || (cur is Border && ((Border)cur).Tag as string == "BarBtn"))
                    return true;
                cur = VisualTreeHelper.GetParent(cur);
            }
            return false;
        }

        private Border MakeBarButton(string text, string tip, out TextBlock label, Action onClick, bool isClose = false)
        {
            Border b = new Border();
            b.Tag = "BarBtn";
            b.CornerRadius = new CornerRadius(4);
            b.BorderThickness = new Thickness(1);
            b.BorderBrush = WpfBrushes.Transparent;
            b.Background = WpfBrushes.Transparent;
            b.Padding = new Thickness(6, 2, 6, 2);
            b.Margin = new Thickness(2, 0, 0, 0);
            b.Cursor = System.Windows.Input.Cursors.Hand;
            b.ToolTip = tip;

            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.FontFamily = FontMain;
            tb.FontSize = 11.5;
            tb.Foreground = isClose ? BrushInkMuted : BrushInkSecondary;
            tb.VerticalAlignment = WpfVerticalAlignment.Center;
            b.Child = tb;
            label = tb;

            b.MouseEnter += delegate
            {
                if (b == _pinBtn && _settings.Pinned) return;
                b.Background = isClose ? BrushCloseHoverBg : BrushSubtle;
                b.BorderBrush = isClose ? WpfBrushes.Transparent : BrushLine;
                tb.Foreground = isClose ? BrushUp : BrushInk;
            };
            b.MouseLeave += delegate
            {
                if (b == _pinBtn) { UpdatePinButtonStyle(); return; }
                b.Background = WpfBrushes.Transparent;
                b.BorderBrush = WpfBrushes.Transparent;
                tb.Foreground = isClose ? BrushInkMuted : BrushInkSecondary;
            };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs ev)
            {
                onClick();
                ev.Handled = true;
            };
            return b;
        }

        private void UpdatePinButtonStyle()
        {
            _pinBtnText.Text = _settings.Pinned ? "已钉" : "钉住";
            if (_settings.Pinned)
            {
                _pinBtn.Background = BrushAccentSoft;
                _pinBtn.BorderBrush = BrushAccentBorder;
                _pinBtnText.Foreground = BrushAccentDark;
            }
            else
            {
                _pinBtn.Background = WpfBrushes.Transparent;
                _pinBtn.BorderBrush = WpfBrushes.Transparent;
                _pinBtnText.Foreground = BrushInkSecondary;
            }
        }

        private static Grid CreateRowGrid()
        {
            Grid g = new Grid();
            for (int i = 0; i < ColWidths.Length; i++)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = i == ColWidths.Length - 1 ? new GridLength(1, GridUnitType.Star) : new GridLength(ColWidths[i])
                });
            }
            return g;
        }

        private static Border BuildTableHeader()
        {
            Border b = new Border();
            b.Background = BrushSubtle;
            b.BorderBrush = BrushLine;
            b.BorderThickness = new Thickness(0, 0, 0, 1);
            b.Padding = new Thickness(0, 6, 0, 6);

            Grid g = CreateRowGrid();
            string[] labels = new string[] { "合约", "价格", "涨跌幅", "天数", "基差", "年化" };
            for (int i = 0; i < labels.Length; i++)
            {
                TextBlock tb = new TextBlock();
                tb.Text = labels[i];
                tb.FontFamily = FontMain;
                tb.FontSize = 12.5;
                tb.FontWeight = FontWeights.Medium;
                tb.Foreground = BrushInkSecondary;
                tb.HorizontalAlignment = i == 0 ? WpfHorizontalAlignment.Left : WpfHorizontalAlignment.Right;
                tb.Padding = i == 0 ? new Thickness(10, 0, 4, 0) : (i == 5 ? new Thickness(4, 0, 10, 0) : new Thickness(4, 0, 6, 0));
                Grid.SetColumn(tb, i);
                g.Children.Add(tb);
            }
            b.Child = g;
            return b;
        }

        private void RenderTable()
        {
            _rowsPanel.Children.Clear();
            List<TableGroup> allGroups = new List<TableGroup>();
            if (_lastIndexView != null) allGroups.AddRange(_lastIndexView.Groups);
            if (_lastIronGroup != null) allGroups.Add(_lastIronGroup);

            if (allGroups.Count == 0)
            {
                TextBlock empty = new TextBlock
                {
                    Text = "正在读取实时贴水行情…",
                    Foreground = BrushInkMuted,
                    FontFamily = FontMain,
                    FontSize = 12.5,
                    HorizontalAlignment = WpfHorizontalAlignment.Center,
                    Margin = new Thickness(0, 32, 0, 32)
                };
                _rowsPanel.Children.Add(empty);
                return;
            }

            for (int gi = 0; gi < allGroups.Count; gi++)
            {
                TableGroup grp = allGroups[gi];
                _rowsPanel.Children.Add(BuildGroupHeaderRow(grp));
                for (int ri = 0; ri < grp.Rows.Count; ri++)
                {
                    _rowsPanel.Children.Add(BuildContractRow(grp.Rows[ri], ri == grp.Rows.Count - 1 && gi == allGroups.Count - 1));
                }
            }

            // 更新标题栏状态
            string datePart = "";
            string modePart = "";
            if (_lastIndexView != null)
            {
                datePart = _lastIndexView.TradeDate != null && _lastIndexView.TradeDate.Length >= 10
                    ? _lastIndexView.TradeDate.Substring(5) : (_lastIndexView.TradeDate ?? "");
                modePart = _lastIndexView.Mode ?? "";
            }
            _metaLabel.Text = string.IsNullOrEmpty(datePart) ? modePart : (datePart + " · " + modePart);
            bool live = (_lastIndexView != null && _lastIndexView.IsLive) || _lastIronLive;
            bool warn = (_lastIndexView != null && _lastIndexView.HasError);
            _statusDot.Foreground = warn ? BrushWarn : (live ? BrushDown : BrushLineStrong);

            // 自适应窗口精确高度
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(AdjustWindowHeight));
        }

        private void AdjustWindowHeight()
        {
            _rowsPanel.Measure(new System.Windows.Size(WindowWidth - 2, double.PositiveInfinity));
            double desiredH = TitleBarHeight + 30.0 + _rowsPanel.DesiredSize.Height + 4.0;
            _dock.UpdateSize(this, WindowWidth, desiredH);
        }

        private static WpfBrush DeltaBrush(double? val)
        {
            if (!val.HasValue || Math.Abs(val.Value) < 1e-9) return BrushInk;
            return val.Value > 0 ? BrushUp : BrushDown;
        }

        private static Border BuildGroupHeaderRow(TableGroup grp)
        {
            Border b = new Border();
            b.Background = BrushAccentSoft;
            b.BorderBrush = BrushLine;
            b.BorderThickness = new Thickness(0, 1, 0, 1);
            b.Padding = new Thickness(0, 6, 0, 6);
            if (!string.IsNullOrEmpty(grp.ToolTipText)) b.ToolTip = grp.ToolTipText;

            Grid g = CreateRowGrid();

            StackPanel namePanel = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = WpfVerticalAlignment.Center, Margin = new Thickness(10, 0, 4, 0) };
            namePanel.Children.Add(new TextBlock
            {
                Text = grp.Name,
                FontFamily = FontMain,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushInk,
                VerticalAlignment = WpfVerticalAlignment.Center
            });
            namePanel.Children.Add(new TextBlock
            {
                Text = " " + grp.Code,
                FontFamily = FontMain,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = BrushInkSecondary,
                VerticalAlignment = WpfVerticalAlignment.Center,
                Margin = new Thickness(2, 1, 0, 0)
            });
            Grid.SetColumn(namePanel, 0);
            g.Children.Add(namePanel);

            TextBlock price = MakeNumCell(grp.PriceText, BrushInk, true, 6);
            Grid.SetColumn(price, 1);
            g.Children.Add(price);

            TextBlock pct = MakeNumCell(grp.ChangePctText, DeltaBrush(grp.ChangePctValue), false, 6);
            Grid.SetColumn(pct, 2);
            g.Children.Add(pct);

            TextBlock st = new TextBlock
            {
                Text = grp.StatusOrTimeText ?? "",
                FontFamily = FontMain,
                FontSize = 11,
                Foreground = grp.StatusWarn ? BrushWarn : BrushInkMuted,
                HorizontalAlignment = WpfHorizontalAlignment.Right,
                VerticalAlignment = WpfVerticalAlignment.Center,
                Padding = new Thickness(4, 0, 10, 0)
            };
            Grid.SetColumn(st, 3);
            Grid.SetColumnSpan(st, 3);
            g.Children.Add(st);

            b.Child = g;
            return b;
        }

        private static Border BuildContractRow(TableRowItem row, bool isLast)
        {
            Border b = new Border();
            b.Background = BrushSurface;
            b.BorderBrush = BrushLine;
            b.BorderThickness = isLast ? new Thickness(0) : new Thickness(0, 0, 0, 1);
            b.Padding = new Thickness(0, 6, 0, 6);
            if (!string.IsNullOrEmpty(row.ToolTipText)) b.ToolTip = row.ToolTipText;

            b.MouseEnter += delegate { b.Background = BrushSubtle; };
            b.MouseLeave += delegate { b.Background = BrushSurface; };

            Grid g = CreateRowGrid();

            // 列 0: 合约名（近月蓝底白字 + 异常琥珀色圆点）
            StackPanel codePanel = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = WpfVerticalAlignment.Center, Margin = new Thickness(10, 0, 4, 0) };
            if (row.HighlightCode)
            {
                Border badge = new Border
                {
                    Background = BrushAccent,
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1, 5, 1)
                };
                TextBlock badgeTb = new TextBlock
                {
                    Text = row.Code,
                    FontFamily = FontMain,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = WpfBrushes.White
                };
                Typography.SetNumeralAlignment(badgeTb, FontNumeralAlignment.Tabular);
                badge.Child = badgeTb;
                codePanel.Children.Add(badge);
            }
            else
            {
                TextBlock codeTb = new TextBlock
                {
                    Text = row.Code,
                    FontFamily = FontMain,
                    FontSize = 13,
                    FontWeight = FontWeights.Medium,
                    Foreground = BrushInk,
                    VerticalAlignment = WpfVerticalAlignment.Center
                };
                Typography.SetNumeralAlignment(codeTb, FontNumeralAlignment.Tabular);
                codePanel.Children.Add(codeTb);
            }
            if (row.ShowWarnDot)
            {
                Border dot = new Border
                {
                    Width = 6,
                    Height = 6,
                    CornerRadius = new CornerRadius(3),
                    Background = BrushWarnDot,
                    Margin = new Thickness(5, 0, 0, 0),
                    VerticalAlignment = WpfVerticalAlignment.Center
                };
                codePanel.Children.Add(dot);
            }
            Grid.SetColumn(codePanel, 0);
            g.Children.Add(codePanel);

            // 列 1: 价格
            TextBlock price = MakeNumCell(row.PriceText, BrushInk, false, 6);
            Grid.SetColumn(price, 1);
            g.Children.Add(price);

            // 列 2: 涨跌幅
            TextBlock pct = MakeNumCell(row.ChangePctText, DeltaBrush(row.ChangePctValue), false, 6);
            Grid.SetColumn(pct, 2);
            g.Children.Add(pct);

            // 列 3: 天数
            TextBlock days = MakeNumCell(row.DaysText, BrushInk, false, 6);
            if (!string.IsNullOrEmpty(row.DaysToolTip)) days.ToolTip = row.DaysToolTip;
            Grid.SetColumn(days, 3);
            g.Children.Add(days);

            // 列 4: 基差
            TextBlock basis = MakeNumCell(row.BasisText, BrushInk, true, 6);
            Grid.SetColumn(basis, 4);
            g.Children.Add(basis);

            // 列 5: 年化（临近交割标注）
            StackPanel annPanel = new StackPanel { Orientation = WpfOrientation.Vertical, HorizontalAlignment = WpfHorizontalAlignment.Right, VerticalAlignment = WpfVerticalAlignment.Center, Margin = new Thickness(4, 0, 10, 0) };
            TextBlock annTb = new TextBlock
            {
                Text = row.AnnualText,
                FontFamily = FontMain,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushInk,
                HorizontalAlignment = WpfHorizontalAlignment.Right
            };
            Typography.SetNumeralAlignment(annTb, FontNumeralAlignment.Tabular);
            annPanel.Children.Add(annTb);
            if (row.NearDelivery)
            {
                annPanel.Children.Add(new TextBlock
                {
                    Text = "临近交割",
                    FontFamily = FontMain,
                    FontSize = 10.5,
                    Foreground = BrushWarn,
                    HorizontalAlignment = WpfHorizontalAlignment.Right
                });
            }
            if (!string.IsNullOrEmpty(row.AnnualToolTip)) annPanel.ToolTip = row.AnnualToolTip;
            Grid.SetColumn(annPanel, 5);
            g.Children.Add(annPanel);

            b.Child = g;
            return b;
        }

        private static TextBlock MakeNumCell(string text, WpfBrush fg, bool bold, double rightPad)
        {
            TextBlock tb = new TextBlock
            {
                Text = text ?? "—",
                FontFamily = FontMain,
                FontSize = 13,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = fg,
                HorizontalAlignment = WpfHorizontalAlignment.Right,
                VerticalAlignment = WpfVerticalAlignment.Center,
                Padding = new Thickness(4, 0, rightPad, 0)
            };
            Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);
            return tb;
        }

        private void SetPeekVisual(DockEdge edge, bool active)
        {
            _peekOverlay.Children.Clear();
            if (!active || edge == DockEdge.None)
            {
                _peekOverlay.Visibility = Visibility.Collapsed;
                return;
            }
            Border stripBg = new Border { Background = BrushSubtle };
            Border accentPill = new Border { Background = BrushAccent, CornerRadius = new CornerRadius(2) };

            if (edge == DockEdge.Right)
            {
                stripBg.Width = DockController.PeekWidth;
                stripBg.HorizontalAlignment = WpfHorizontalAlignment.Left;
                accentPill.Width = 4;
                accentPill.Height = 96;
                accentPill.HorizontalAlignment = WpfHorizontalAlignment.Left;
                accentPill.VerticalAlignment = WpfVerticalAlignment.Center;
                accentPill.Margin = new Thickness(1, 0, 0, 0);
            }
            else if (edge == DockEdge.Left)
            {
                stripBg.Width = DockController.PeekWidth;
                stripBg.HorizontalAlignment = WpfHorizontalAlignment.Right;
                accentPill.Width = 4;
                accentPill.Height = 96;
                accentPill.HorizontalAlignment = WpfHorizontalAlignment.Right;
                accentPill.VerticalAlignment = WpfVerticalAlignment.Center;
                accentPill.Margin = new Thickness(0, 0, 1, 0);
            }
            else if (edge == DockEdge.Top)
            {
                stripBg.Height = DockController.PeekWidth;
                stripBg.VerticalAlignment = WpfVerticalAlignment.Bottom;
                accentPill.Height = 4;
                accentPill.Width = 96;
                accentPill.VerticalAlignment = WpfVerticalAlignment.Bottom;
                accentPill.HorizontalAlignment = WpfHorizontalAlignment.Center;
                accentPill.Margin = new Thickness(0, 0, 0, 1);
            }

            _peekOverlay.Children.Add(stripBg);
            _peekOverlay.Children.Add(accentPill);
            _peekOverlay.Visibility = Visibility.Visible;
        }

        // ------------------------------------------------------------ Data Fetching
        private void TriggerManualRefresh()
        {
            _refreshBtnText.Text = "刷新中";
            TriggerIndexFetch(true);
            TriggerIronFetch(true);
        }

        private void TriggerIndexFetch(bool manual)
        {
            if (_fetchingIndex) return;
            _fetchingIndex = true;
            Task.Run(delegate
            {
                BasisSnapshotView view = null;
                try { view = _indexEngine.Snapshot(manual); }
                catch { }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _fetchingIndex = false;
                    if (!_fetchingIron) _refreshBtnText.Text = "刷新";
                    if (view != null)
                    {
                        _lastIndexView = view;
                        RenderTable();
                        _indexTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(500, view.NextRefreshMs));
                    }
                    else
                    {
                        _indexTimer.Interval = TimeSpan.FromMilliseconds(15000);
                    }
                    if (!_exiting) _indexTimer.Start();
                }));
            });
        }

        private void TriggerIronFetch(bool manual)
        {
            if (_fetchingIron) return;
            _fetchingIron = true;
            Task.Run(delegate
            {
                Tuple<TableGroup, int, bool> res = null;
                try { res = _ironEngine.Snapshot(manual); }
                catch { }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _fetchingIron = false;
                    if (!_fetchingIndex) _refreshBtnText.Text = "刷新";
                    if (res != null)
                    {
                        _lastIronGroup = res.Item1;
                        _lastIronLive = res.Item3;
                        RenderTable();
                        _ironTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(500, res.Item2));
                    }
                    else
                    {
                        _ironTimer.Interval = TimeSpan.FromMilliseconds(15000);
                    }
                    if (!_exiting) _ironTimer.Start();
                }));
            });
        }

        private void OnHoverTick(object sender, EventArgs e)
        {
            string action = _dock.OnTick(this, SetPeekVisual);
            if (action == "reveal")
            {
                long now = MonotonicClock.ElapsedMs;
                if (now - _lastRevealRefreshTick >= 15000)
                {
                    _lastRevealRefreshTick = now;
                    TriggerIndexFetch(false);
                    TriggerIronFetch(false);
                }
            }
        }

        // ------------------------------------------------------------ Tray & Actions
        private void BuildTray()
        {
            _trayMenu = new ContextMenuStrip();
            _trayMenu.Opening += delegate { _dock.MenuOpen = true; };
            _trayMenu.Closed += delegate { _dock.MenuOpen = false; };

            ToolStripMenuItem miShow = new ToolStripMenuItem("显示 / 展开看板");
            miShow.Click += delegate { ActivateFromExternal(); };
            _trayMenu.Items.Add(miShow);

            ToolStripMenuItem miHide = new ToolStripMenuItem("隐藏到托盘");
            miHide.Click += delegate { Hide(); };
            _trayMenu.Items.Add(miHide);

            ToolStripMenuItem miRef = new ToolStripMenuItem("立即刷新");
            miRef.Click += delegate { TriggerManualRefresh(); };
            _trayMenu.Items.Add(miRef);

            _trayMenu.Items.Add(new ToolStripSeparator());

            _miPin = new ToolStripMenuItem("钉住（暂停贴边隐藏）") { CheckOnClick = true, Checked = _settings.Pinned };
            _miPin.Click += delegate { TogglePinned(_miPin.Checked); };
            _trayMenu.Items.Add(_miPin);

            _miTop = new ToolStripMenuItem("窗口置顶") { CheckOnClick = true, Checked = _settings.AlwaysOnTop };
            _miTop.Click += delegate { ToggleTopmost(_miTop.Checked); };
            _trayMenu.Items.Add(_miTop);

            ToolStripMenuItem miOpacity = new ToolStripMenuItem("透明度");
            double[] presets = new double[] { 1.00, 0.96, 0.90, 0.82, 0.72 };
            for (int i = 0; i < presets.Length; i++)
            {
                double val = presets[i];
                ToolStripMenuItem sub = new ToolStripMenuItem(string.Format(CultureInfo.InvariantCulture, "{0}%", (int)Math.Round(val * 100.0)));
                sub.Checked = Math.Abs(_settings.Opacity - val) < 0.03;
                sub.Click += delegate { SetOpacityPreset(val); };
                miOpacity.DropDownItems.Add(sub);
                _opacityItems.Add(Tuple.Create(val, sub));
            }
            _trayMenu.Items.Add(miOpacity);

            _trayMenu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miReset = new ToolStripMenuItem("重置位置（贴靠右侧）");
            miReset.Click += delegate { ResetPosition(); };
            _trayMenu.Items.Add(miReset);

            ToolStripMenuItem miQuit = new ToolStripMenuItem("退出看板");
            miQuit.Click += delegate { QuitApp(); };
            _trayMenu.Items.Add(miQuit);

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = CreateTrayIcon();
            _trayIcon.Text = "贴水桌面悬浮看板";
            _trayIcon.ContextMenuStrip = _trayMenu;
            _trayIcon.Visible = true;
            _trayIcon.MouseClick += delegate(object s, System.Windows.Forms.MouseEventArgs ev)
            {
                if (ev.Button == MouseButtons.Left)
                {
                    if (IsVisible && !_dock.IsHidden) Hide();
                    else ActivateFromExternal();
                }
            };
        }

        private static Icon CreateTrayIcon()
        {
            try
            {
                string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                {
                    Icon extracted = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
                    if (extracted != null) return extracted;
                }
            }
            catch
            {
            }
            return SystemIcons.Application;
        }

        private void TogglePinned(bool pinned)
        {
            _settings.Pinned = pinned;
            _miPin.Checked = pinned;
            UpdatePinButtonStyle();
            _dock.SetPinned(pinned, this, SetPeekVisual);
            SettingsStore.Save(_settings);
        }

        private void ToggleTopmost(bool topmost)
        {
            _settings.AlwaysOnTop = topmost;
            _miTop.Checked = topmost;
            Topmost = topmost;
            SettingsStore.Save(_settings);
        }

        private void SetOpacityPreset(double value)
        {
            _settings.Opacity = value;
            Opacity = value;
            for (int i = 0; i < _opacityItems.Count; i++)
                _opacityItems[i].Item2.Checked = Math.Abs(_opacityItems[i].Item1 - value) < 0.03;
            SettingsStore.Save(_settings);
        }

        private void ResetPosition()
        {
            List<Rect> screens = DockController.GetAllScreenWorkAreasDip(this);
            Rect s = screens[0];
            double h = ActualHeight > 0 ? ActualHeight : Height;
            Rect target = DockController.ComputeShownRect(
                new Rect(s.Right - WindowWidth, s.Top + Math.Max(24.0, (s.Height - h) / 2.0), WindowWidth, h),
                s, DockEdge.Right);
            _dock.ForceDock(DockEdge.Right, target);
            _dock.SetGracePeriodMs(2000);
            SetPeekVisual(DockEdge.Right, false);
            Show();
            DockController.AnimateTo(this, target.Left, target.Top);
            _settings.SetDockEdge(DockEdge.Right);
            _settings.X = target.Left;
            _settings.Y = target.Top;
            SettingsStore.Save(_settings);
        }

        public void ActivateFromExternal()
        {
            _dock.SetGracePeriodMs(2000);
            if (!IsVisible) Show();
            _dock.Reveal(this, SetPeekVisual);
            Topmost = _settings.AlwaysOnTop;
            Activate();
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_exiting)
            {
                e.Cancel = true;
                Hide();
            }
        }

        public void QuitApp()
        {
            _exiting = true;
            SettingsStore.Save(_settings);
            _hoverTimer.Stop();
            _indexTimer.Stop();
            _ironTimer.Stop();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            System.Windows.Application.Current.Shutdown();
        }
    }
}
