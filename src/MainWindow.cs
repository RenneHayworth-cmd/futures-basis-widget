using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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
        private const int GWLP_WNDPROC = -4;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_LAYERED = 0x00080000;
        private const uint LWA_ALPHA = 0x00000002;
        private const int WM_STYLECHANGING = 0x007C;
        private const int WM_NCDESTROY = 0x0082;

        [StructLayout(LayoutKind.Sequential)]
        private struct STYLESTRUCT
        {
            public int styleOld;
            public int styleNew;
        }

        private delegate IntPtr WndProcDelegate(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

        private sealed class LayeredSubclassState
        {
            public IntPtr PrevWndProc;
            public WndProcDelegate Proc;
            public bool WantLayered;
        }

        private static readonly Dictionary<IntPtr, LayeredSubclassState> LayeredSubclasses = new Dictionary<IntPtr, LayeredSubclassState>();

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
        private static extern IntPtr SetWindowLong32(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
        private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

        private static IntPtr SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
        {
            return IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : SetWindowLong32(hWnd, nIndex, dwNewLong);
        }

        private static LayeredSubclassState EnsureLayeredSubclass(IntPtr hwnd)
        {
            LayeredSubclassState st;
            if (LayeredSubclasses.TryGetValue(hwnd, out st))
                return st;
            st = new LayeredSubclassState();
            st.Proc = delegate(IntPtr h, int msg, IntPtr wParam, IntPtr lParam)
            {
                IntPtr prev = st.PrevWndProc;
                IntPtr res = CallWindowProc(prev, h, msg, wParam, lParam);
                if (msg == WM_STYLECHANGING && wParam.ToInt32() == GWL_EXSTYLE && st.WantLayered && lParam != IntPtr.Zero)
                {
                    STYLESTRUCT ss = (STYLESTRUCT)Marshal.PtrToStructure(lParam, typeof(STYLESTRUCT));
                    ss.styleNew |= WS_EX_LAYERED;
                    Marshal.StructureToPtr(ss, lParam, false);
                }
                else if (msg == WM_NCDESTROY)
                {
                    LayeredSubclasses.Remove(h);
                }
                return res;
            };
            IntPtr procPtr = Marshal.GetFunctionPointerForDelegate(st.Proc);
            IntPtr prevProc = SetWindowLongPtrCompat(hwnd, GWLP_WNDPROC, procPtr);
            if (prevProc == IntPtr.Zero) return null;
            st.PrevWndProc = prevProc;
            LayeredSubclasses[hwnd] = st;
            return st;
        }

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
        private static readonly WpfBrush BrushDown = FrozenBrush(0x12, 0x8A, 0x46);
        private static readonly WpfBrush BrushWarn = FrozenBrush(0xB4, 0x53, 0x09);
        private static readonly WpfBrush BrushWarnDot = FrozenBrush(0xD9, 0x77, 0x06);
        private static readonly WpfBrush BrushCloseHoverBg = FrozenBrush(0xFE, 0xE2, 0xE2);
        private static readonly WpfFontFamily FontMain = new WpfFontFamily("Microsoft YaHei UI, Segoe UI");

        private const double WindowWidth = 426.0;
        private const double TitleBarHeight = 32.0;
        private static readonly double[] ColWidths = new double[] { 102, 68, 66, 46, 66, 76 };

        private readonly WidgetSettings _settings;
        private readonly DockController _dock;
        private readonly IndexBasisEngine _indexEngine;
        private readonly DceBasisEngine _ironEngine;
        private readonly DceBasisEngine _mealEngine;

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
        private readonly Dictionary<string, ToolStripMenuItem> _symbolMenuItems = new Dictionary<string, ToolStripMenuItem>(StringComparer.OrdinalIgnoreCase);
        private const string KeepSymbolsMenuOpenTag = "KeepSymbolsMenuOpen";
        private bool _keepSymbolsMenuOpen = false;
        private int _keepSymbolsMenuOpenToken = 0;

        private DispatcherTimer _hoverTimer;
        private DispatcherTimer _indexTimer;
        private DispatcherTimer _ironTimer;
        private DispatcherTimer _mealTimer;

        private bool _dragging = false;
        private System.Windows.Point _dragStartMouse;
        private double _dragStartLeft;
        private double _dragStartTop;
        private bool _exiting = false;
        private bool _fetchingIndex = false;
        private bool _fetchingIron = false;
        private bool _fetchingMeal = false;
        private bool _syncingHolidays = false;
        private string _lastHolidayCheckDate = "";
        private long _lastHolidayRolloverProbeTick = 0;
        private bool _pendingCalendarRefreshIndex = false;
        private bool _pendingCalendarRefreshIron = false;
        private bool _pendingCalendarRefreshMeal = false;
        private int _indexGeneration = 0;
        private int _ironGeneration = 0;
        private int _mealGeneration = 0;
        private long _lastRevealRefreshTick = -999999;

        private BasisSnapshotView _lastIndexView;
        private DceSnapshotResult _lastIronResult;
        private DceSnapshotResult _lastMealResult;

        public MainWindow()
        {
            _settings = SettingsStore.Load();
            _dock = new DockController(_settings.GetDockEdge(), _settings.Pinned);
            _indexEngine = new IndexBasisEngine(Path.Combine(AppPaths.CacheDir, "index_basis_native.json"));
            _ironEngine = new DceBasisEngine(DceCommoditySpec.Iron, Path.Combine(AppPaths.CacheDir, DceCommoditySpec.Iron.CacheFileName));
            _mealEngine = new DceBasisEngine(DceCommoditySpec.Meal, Path.Combine(AppPaths.CacheDir, DceCommoditySpec.Meal.CacheFileName));

            Title = "贴水看板";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = _settings.AlwaysOnTop;
            Opacity = 1.0;
            Background = BrushCanvas;
            Width = WindowWidth;
            Height = 472;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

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

            _mealTimer = new DispatcherTimer();
            _mealTimer.Tick += delegate { _mealTimer.Stop(); TriggerMealFetch(false); };
        }

        private static WpfBrush FrozenBrush(byte r, byte g, byte b)
        {
            SolidColorBrush brush = new SolidColorBrush(WpfColor.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        internal static void ApplyWindowOpacity(IntPtr hwnd, double opacity)
        {
            if (hwnd == IntPtr.Zero) return;
            if (double.IsNaN(opacity) || double.IsInfinity(opacity) || opacity < 0.55) opacity = 0.55;
            if (opacity > 1.0) opacity = 1.0;

            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            if (opacity >= 0.995)
            {
                LayeredSubclassState st;
                if (LayeredSubclasses.TryGetValue(hwnd, out st))
                    st.WantLayered = false;
                if ((exStyle & WS_EX_LAYERED) != 0)
                {
                    SetWindowLong(hwnd, GWL_EXSTYLE, exStyle & ~WS_EX_LAYERED);
                }
            }
            else
            {
                LayeredSubclassState st = EnsureLayeredSubclass(hwnd);
                if (st != null) st.WantLayered = true;
                if ((exStyle & WS_EX_LAYERED) == 0)
                {
                    SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_LAYERED);
                }
                byte alpha = (byte)Math.Round(opacity * 255.0);
                SetLayeredWindowAttributes(hwnd, 0, alpha, LWA_ALPHA);
            }
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW);
            ApplyWindowOpacity(hwnd, _settings.Opacity);
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            InitGeometry();
            TriggerEnabledFetches(false);
            TriggerHolidaySync();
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

            // 行容器
            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sv.Background = BrushSurface;

            _rowsPanel = new StackPanel();
            _rowsPanel.Orientation = WpfOrientation.Vertical;
            _rowsPanel.Background = BrushSurface;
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
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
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
            TextBlock author = new TextBlock
            {
                Text = "by 桃囍耶耶",
                FontFamily = FontMain,
                FontSize = 11,
                Foreground = BrushInkMuted,
                VerticalAlignment = WpfVerticalAlignment.Center,
                Margin = new Thickness(5, 1, 0, 0)
            };
            left.Children.Add(_statusDot);
            left.Children.Add(title);
            left.Children.Add(author);
            Grid.SetColumn(left, 0);
            g.Children.Add(left);

            _metaLabel = new TextBlock
            {
                Text = "连接中",
                FontFamily = FontMain,
                FontSize = 11,
                Foreground = BrushInkMuted,
                HorizontalAlignment = WpfHorizontalAlignment.Center,
                VerticalAlignment = WpfVerticalAlignment.Center,
                Margin = new Thickness(6, 1, 6, 0)
            };
            Grid.SetColumn(_metaLabel, 1);
            g.Children.Add(_metaLabel);

            StackPanel right = new StackPanel
            {
                Orientation = WpfOrientation.Horizontal,
                HorizontalAlignment = WpfHorizontalAlignment.Right,
                VerticalAlignment = WpfVerticalAlignment.Center
            };
            _refreshBtn = MakeBarButton("刷新", "立即刷新当前已选标的贴水", out _refreshBtnText, delegate { TriggerManualRefresh(); });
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
            Grid.SetColumn(right, 2);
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
                tb.FontSize = 12;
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
            List<string> enabledIndex = GetEnabledIndexSymbols();
            bool hasIndexEnabled = enabledIndex.Count > 0;
            bool ironEnabled = IsIronEnabled();
            bool mealEnabled = IsMealEnabled();

            List<TableGroup> allGroups = new List<TableGroup>();
            if (hasIndexEnabled && _lastIndexView != null && _lastIndexView.Groups != null)
            {
                Dictionary<string, TableGroup> indexByCode = new Dictionary<string, TableGroup>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < _lastIndexView.Groups.Count; i++)
                {
                    TableGroup g = _lastIndexView.Groups[i];
                    if (g != null && !string.IsNullOrEmpty(g.Code))
                        indexByCode[g.Code] = g;
                }
                for (int i = 0; i < BasisCatalog.IndexSymbols.Length; i++)
                {
                    string sym = BasisCatalog.IndexSymbols[i];
                    TableGroup matched;
                    if (_settings.IsSymbolEnabled(sym) && indexByCode.TryGetValue(sym, out matched))
                    {
                        allGroups.Add(matched);
                    }
                }
            }
            if (ironEnabled && _lastIronResult != null && _lastIronResult.Group != null)
            {
                allGroups.Add(_lastIronResult.Group);
            }
            if (mealEnabled && _lastMealResult != null && _lastMealResult.Group != null)
            {
                allGroups.Add(_lastMealResult.Group);
            }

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
                UpdateTitleBarStatus(hasIndexEnabled, ironEnabled, mealEnabled);
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(AdjustWindowHeight));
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

            UpdateTitleBarStatus(hasIndexEnabled, ironEnabled, mealEnabled);

            // 自适应窗口精确高度
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(AdjustWindowHeight));
        }

        private static string FormatMetaText(string tradeDate, string mode)
        {
            string datePart = "";
            if (!string.IsNullOrEmpty(tradeDate))
            {
                datePart = tradeDate.Length >= 10 ? tradeDate.Substring(5) : tradeDate;
            }
            string modePart = mode ?? "";
            if (string.IsNullOrEmpty(datePart)) return modePart;
            if (string.IsNullOrEmpty(modePart)) return datePart;
            return datePart + " · " + modePart;
        }

        private static bool HasMeta(string tradeDate, string mode)
        {
            return !string.IsNullOrEmpty(tradeDate) || !string.IsNullOrEmpty(mode);
        }

        public static string ResolveTitleBarMeta(BasisSnapshotView activeIndex, DceSnapshotResult activeIron, DceSnapshotResult activeMeal)
        {
            if (activeIndex != null && activeIndex.IsLive && HasMeta(activeIndex.TradeDate, activeIndex.Mode))
                return FormatMetaText(activeIndex.TradeDate, activeIndex.Mode);
            if (activeIron != null && activeIron.IsLive && HasMeta(activeIron.TradeDate, activeIron.Mode))
                return FormatMetaText(activeIron.TradeDate, activeIron.Mode);
            if (activeMeal != null && activeMeal.IsLive && HasMeta(activeMeal.TradeDate, activeMeal.Mode))
                return FormatMetaText(activeMeal.TradeDate, activeMeal.Mode);

            if (activeIndex != null && HasMeta(activeIndex.TradeDate, activeIndex.Mode))
                return FormatMetaText(activeIndex.TradeDate, activeIndex.Mode);
            if (activeIron != null && HasMeta(activeIron.TradeDate, activeIron.Mode))
                return FormatMetaText(activeIron.TradeDate, activeIron.Mode);
            if (activeMeal != null && HasMeta(activeMeal.TradeDate, activeMeal.Mode))
                return FormatMetaText(activeMeal.TradeDate, activeMeal.Mode);

            return "连接中";
        }

        private void UpdateTitleBarStatus(bool hasIndexEnabled, bool ironEnabled, bool mealEnabled)
        {
            BasisSnapshotView activeIndex = (hasIndexEnabled && _lastIndexView != null
                && _lastIndexView.Groups != null && _lastIndexView.Groups.Count > 0)
                ? _lastIndexView : null;
            DceSnapshotResult activeIron = (ironEnabled && _lastIronResult != null) ? _lastIronResult : null;
            DceSnapshotResult activeMeal = (mealEnabled && _lastMealResult != null) ? _lastMealResult : null;

            _metaLabel.Text = ResolveTitleBarMeta(activeIndex, activeIron, activeMeal);

            bool live = (activeIndex != null && activeIndex.IsLive)
                || (activeIron != null && activeIron.IsLive)
                || (activeMeal != null && activeMeal.IsLive);
            bool warn = (activeIndex != null && activeIndex.HasError)
                || (activeIron != null && activeIron.HasError)
                || (activeMeal != null && activeMeal.HasError);
            _statusDot.Foreground = warn ? BrushWarn : (live ? BrushDown : BrushLineStrong);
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
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushInk,
                VerticalAlignment = WpfVerticalAlignment.Center
            });
            namePanel.Children.Add(new TextBlock
            {
                Text = " " + grp.Code,
                FontFamily = FontMain,
                FontSize = 11,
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
            b.Padding = new Thickness(0, 5.5, 0, 5.5);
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
                badge.Child = new TextBlock
                {
                    Text = row.Code,
                    FontFamily = FontMain,
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = WpfBrushes.White
                };
                codePanel.Children.Add(badge);
            }
            else
            {
                codePanel.Children.Add(new TextBlock
                {
                    Text = row.Code,
                    FontFamily = FontMain,
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = BrushInk,
                    VerticalAlignment = WpfVerticalAlignment.Center
                });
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
            annPanel.Children.Add(new TextBlock
            {
                Text = row.AnnualText,
                FontFamily = FontMain,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushInk,
                HorizontalAlignment = WpfHorizontalAlignment.Right
            });
            if (row.NearDelivery)
            {
                annPanel.Children.Add(new TextBlock
                {
                    Text = "临近交割",
                    FontFamily = FontMain,
                    FontSize = 10,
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
            return new TextBlock
            {
                Text = text ?? "—",
                FontFamily = FontMain,
                FontSize = 12.5,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = fg,
                HorizontalAlignment = WpfHorizontalAlignment.Right,
                VerticalAlignment = WpfVerticalAlignment.Center,
                Padding = new Thickness(4, 0, rightPad, 0)
            };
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
        private List<string> GetEnabledIndexSymbols()
        {
            List<string> enabled = _settings.GetEnabledSymbols();
            List<string> indexSyms = new List<string>();
            for (int i = 0; i < enabled.Count; i++)
            {
                if (BasisCatalog.IsIndexSymbol(enabled[i]))
                    indexSyms.Add(enabled[i]);
            }
            return indexSyms;
        }

        private bool IsIronEnabled()
        {
            return _settings.IsSymbolEnabled(DceCommoditySpec.Iron.Symbol);
        }

        private bool IsMealEnabled()
        {
            return _settings.IsSymbolEnabled(DceCommoditySpec.Meal.Symbol);
        }

        private void UpdateRefreshButtonLabel()
        {
            if (!_fetchingIndex && !_fetchingIron && !_fetchingMeal)
            {
                _refreshBtnText.Text = "刷新";
            }
        }

        private void TriggerEnabledFetches(bool manual)
        {
            if (GetEnabledIndexSymbols().Count > 0)
                TriggerIndexFetch(manual);
            if (IsIronEnabled())
                TriggerIronFetch(manual);
            if (IsMealEnabled())
                TriggerMealFetch(manual);
        }

        private void TriggerManualRefresh()
        {
            _refreshBtnText.Text = "刷新中";
            TriggerEnabledFetches(true);
            UpdateRefreshButtonLabel();
        }

        private void CheckHolidaySyncOnDateRollover()
        {
            if (_exiting || _syncingHolidays) return;
            string today = MarketCalendar.NowShanghai().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (today != _lastHolidayCheckDate)
            {
                TriggerHolidaySync();
            }
        }

        private void MaybeCheckHolidayDateRollover()
        {
            if (_exiting || _syncingHolidays) return;
            long nowTick = MonotonicClock.ElapsedMs;
            if (nowTick - _lastHolidayRolloverProbeTick < 600000) return;
            _lastHolidayRolloverProbeTick = nowTick;
            DateTime now = MarketCalendar.NowShanghai();
            string today = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (today != _lastHolidayCheckDate || MarketCalendar.GetYearsNeedingFetch(now, false).Count > 0)
            {
                TriggerHolidaySync();
            }
        }

        private void TriggerHolidaySync()
        {
            if (_syncingHolidays || _exiting) return;
            DateTime now = MarketCalendar.NowShanghai();
            _lastHolidayCheckDate = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            _lastHolidayRolloverProbeTick = MonotonicClock.ElapsedMs;
            if (MarketCalendar.GetYearsNeedingFetch(now, false).Count == 0) return;

            _syncingHolidays = true;
            Task.Run(delegate
            {
                bool updated = false;
                try { updated = HolidaySyncService.SyncMissingYears(now, false); }
                catch { }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _syncingHolidays = false;
                    if (updated && !_exiting)
                    {
                        _indexEngine.InvalidateView();
                        _ironEngine.InvalidateView();
                        _mealEngine.InvalidateView();

                        if (GetEnabledIndexSymbols().Count > 0)
                        {
                            if (_fetchingIndex) _pendingCalendarRefreshIndex = true;
                            else TriggerIndexFetch(false);
                        }
                        if (IsIronEnabled())
                        {
                            if (_fetchingIron) _pendingCalendarRefreshIron = true;
                            else TriggerIronFetch(false);
                        }
                        if (IsMealEnabled())
                        {
                            if (_fetchingMeal) _pendingCalendarRefreshMeal = true;
                            else TriggerMealFetch(false);
                        }
                    }
                }));
            });
        }

        private void TriggerIndexFetch(bool manual)
        {
            if (_exiting) return;
            CheckHolidaySyncOnDateRollover();
            List<string> activeProducts = GetEnabledIndexSymbols();
            if (activeProducts.Count == 0)
            {
                _indexTimer.Stop();
                _lastIndexView = null;
                _pendingCalendarRefreshIndex = false;
                UpdateRefreshButtonLabel();
                return;
            }
            if (_fetchingIndex) return;
            _fetchingIndex = true;
            int requestGen = _indexGeneration;
            Task.Run(delegate
            {
                BasisSnapshotView view = null;
                try { view = _indexEngine.Snapshot(manual, activeProducts); }
                catch { }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _fetchingIndex = false;
                    UpdateRefreshButtonLabel();
                    if (_exiting) return;

                    if (GetEnabledIndexSymbols().Count == 0)
                    {
                        _indexTimer.Stop();
                        _lastIndexView = null;
                        _pendingCalendarRefreshIndex = false;
                        return;
                    }

                    bool selectionChanged = (requestGen != _indexGeneration);
                    if (view != null && !selectionChanged)
                    {
                        _lastIndexView = view;
                        RenderTable();
                        _indexTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(500, view.NextRefreshMs));
                    }
                    else if (!selectionChanged)
                    {
                        _indexTimer.Interval = TimeSpan.FromMilliseconds(15000);
                    }

                    if (selectionChanged || _pendingCalendarRefreshIndex)
                    {
                        _pendingCalendarRefreshIndex = false;
                        TriggerIndexFetch(false);
                    }
                    else
                    {
                        _indexTimer.Start();
                    }
                }));
            });
        }

        private void TriggerIronFetch(bool manual)
        {
            if (_exiting) return;
            CheckHolidaySyncOnDateRollover();
            if (!IsIronEnabled())
            {
                _ironTimer.Stop();
                _lastIronResult = null;
                _pendingCalendarRefreshIron = false;
                UpdateRefreshButtonLabel();
                return;
            }
            if (_fetchingIron) return;
            _fetchingIron = true;
            int requestGen = _ironGeneration;
            Task.Run(delegate
            {
                DceSnapshotResult res = null;
                try { res = _ironEngine.Snapshot(manual); }
                catch { }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _fetchingIron = false;
                    UpdateRefreshButtonLabel();
                    if (_exiting) return;

                    if (!IsIronEnabled())
                    {
                        _ironTimer.Stop();
                        _lastIronResult = null;
                        _pendingCalendarRefreshIron = false;
                        return;
                    }

                    bool selectionChanged = (requestGen != _ironGeneration);
                    if (res != null && !selectionChanged)
                    {
                        _lastIronResult = res;
                        RenderTable();
                        _ironTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(500, res.NextRefreshMs));
                    }
                    else if (!selectionChanged)
                    {
                        _ironTimer.Interval = TimeSpan.FromMilliseconds(15000);
                    }

                    if (selectionChanged || _pendingCalendarRefreshIron)
                    {
                        _pendingCalendarRefreshIron = false;
                        TriggerIronFetch(false);
                    }
                    else
                    {
                        _ironTimer.Start();
                    }
                }));
            });
        }

        private void TriggerMealFetch(bool manual)
        {
            if (_exiting) return;
            CheckHolidaySyncOnDateRollover();
            if (!IsMealEnabled())
            {
                _mealTimer.Stop();
                _lastMealResult = null;
                _pendingCalendarRefreshMeal = false;
                UpdateRefreshButtonLabel();
                return;
            }
            if (_fetchingMeal) return;
            _fetchingMeal = true;
            int requestGen = _mealGeneration;
            Task.Run(delegate
            {
                DceSnapshotResult res = null;
                try { res = _mealEngine.Snapshot(manual); }
                catch { }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _fetchingMeal = false;
                    UpdateRefreshButtonLabel();
                    if (_exiting) return;

                    if (!IsMealEnabled())
                    {
                        _mealTimer.Stop();
                        _lastMealResult = null;
                        _pendingCalendarRefreshMeal = false;
                        return;
                    }

                    bool selectionChanged = (requestGen != _mealGeneration);
                    if (res != null && !selectionChanged)
                    {
                        _lastMealResult = res;
                        RenderTable();
                        _mealTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(500, res.NextRefreshMs));
                    }
                    else if (!selectionChanged)
                    {
                        _mealTimer.Interval = TimeSpan.FromMilliseconds(15000);
                    }

                    if (selectionChanged || _pendingCalendarRefreshMeal)
                    {
                        _pendingCalendarRefreshMeal = false;
                        TriggerMealFetch(false);
                    }
                    else
                    {
                        _mealTimer.Start();
                    }
                }));
            });
        }

        private void OnHoverTick(object sender, EventArgs e)
        {
            MaybeCheckHolidayDateRollover();
            string action = _dock.OnTick(this, SetPeekVisual);
            if (action == "reveal")
            {
                long now = MonotonicClock.ElapsedMs;
                if (now - _lastRevealRefreshTick >= 15000)
                {
                    _lastRevealRefreshTick = now;
                    TriggerEnabledFetches(false);
                }
            }
        }

        // ------------------------------------------------------------ Tray & Actions
        private void BuildTray()
        {
            _trayMenu = new ContextMenuStrip();
            _trayMenu.Opening += delegate
            {
                _keepSymbolsMenuOpen = false;
                _keepSymbolsMenuOpenToken++;
                _dock.MenuOpen = true;
                SyncSymbolMenuChecks();
            };
            _trayMenu.ItemClicked += delegate(object s, ToolStripItemClickedEventArgs ev)
            {
                if (!IsKeepSymbolsMenuOpenItem(ev.ClickedItem))
                {
                    _keepSymbolsMenuOpen = false;
                    _keepSymbolsMenuOpenToken++;
                }
            };
            _trayMenu.Closing += OnSymbolsAwareMenuClosing;
            _trayMenu.Closed += delegate
            {
                _keepSymbolsMenuOpen = false;
                _keepSymbolsMenuOpenToken++;
                _dock.MenuOpen = false;
            };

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

            ToolStripMenuItem miSymbols = new ToolStripMenuItem("显示标的");
            miSymbols.DropDown.AutoClose = true;
            miSymbols.DropDown.ItemClicked += delegate(object s, ToolStripItemClickedEventArgs ev)
            {
                _keepSymbolsMenuOpen = IsKeepSymbolsMenuOpenItem(ev.ClickedItem);
                _keepSymbolsMenuOpenToken++;
            };
            miSymbols.DropDown.Closing += OnSymbolsAwareMenuClosing;
            miSymbols.DropDown.Closed += delegate
            {
                _keepSymbolsMenuOpen = false;
                _keepSymbolsMenuOpenToken++;
            };
            AddSymbolMenuItem(miSymbols, "IH", "上证50 (IH)");
            AddSymbolMenuItem(miSymbols, "IF", "沪深300 (IF)");
            AddSymbolMenuItem(miSymbols, "IC", "中证500 (IC)");
            AddSymbolMenuItem(miSymbols, "IM", "中证1000 (IM)");
            miSymbols.DropDownItems.Add(new ToolStripSeparator());
            AddSymbolMenuItem(miSymbols, "I", "铁矿石 (I)");
            AddSymbolMenuItem(miSymbols, "M", "豆粕 (M)");
            miSymbols.DropDownItems.Add(new ToolStripSeparator());
            ToolStripMenuItem miResetSymbols = new ToolStripMenuItem("恢复默认（IC / IM / 铁矿石）");
            miResetSymbols.Tag = KeepSymbolsMenuOpenTag;
            miResetSymbols.MouseDown += OnKeepSymbolsMenuItemMouseDown;
            miResetSymbols.Click += delegate { ResetDefaultSymbols(); };
            miSymbols.DropDownItems.Add(miResetSymbols);
            SyncSymbolMenuChecks();
            _trayMenu.Items.Add(miSymbols);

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

        private static bool IsKeepSymbolsMenuOpenItem(ToolStripItem item)
        {
            return item != null && string.Equals(item.Tag as string, KeepSymbolsMenuOpenTag, StringComparison.Ordinal);
        }

        private void OnKeepSymbolsMenuItemMouseDown(object sender, System.Windows.Forms.MouseEventArgs e)
        {
            if (e != null && e.Button == MouseButtons.Left)
            {
                _keepSymbolsMenuOpen = true;
                _keepSymbolsMenuOpenToken++;
            }
        }

        private void OnSymbolsAwareMenuClosing(object sender, ToolStripDropDownClosingEventArgs e)
        {
            if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked && _keepSymbolsMenuOpen)
            {
                e.Cancel = true;
                int token = _keepSymbolsMenuOpenToken;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    if (_keepSymbolsMenuOpenToken == token)
                    {
                        _keepSymbolsMenuOpen = false;
                    }
                }));
                return;
            }
            _keepSymbolsMenuOpen = false;
            _keepSymbolsMenuOpenToken++;
        }

        private void AddSymbolMenuItem(ToolStripMenuItem parent, string symbol, string label)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(label);
            item.Tag = KeepSymbolsMenuOpenTag;
            item.CheckOnClick = false;
            item.MouseDown += OnKeepSymbolsMenuItemMouseDown;
            item.Click += delegate { ToggleSymbol(symbol); };
            parent.DropDownItems.Add(item);
            _symbolMenuItems[symbol] = item;
        }

        private void SyncSymbolMenuChecks()
        {
            foreach (KeyValuePair<string, ToolStripMenuItem> kv in _symbolMenuItems)
            {
                kv.Value.Checked = _settings.IsSymbolEnabled(kv.Key);
            }
        }

        private void ToggleSymbol(string symbol)
        {
            List<string> current = _settings.GetEnabledSymbols();
            bool currentlyEnabled = _settings.IsSymbolEnabled(symbol);
            if (currentlyEnabled)
            {
                if (current.Count <= 1)
                {
                    SyncSymbolMenuChecks();
                    return;
                }
                List<string> next = new List<string>();
                for (int i = 0; i < current.Count; i++)
                {
                    if (!string.Equals(current[i], symbol, StringComparison.OrdinalIgnoreCase))
                        next.Add(current[i]);
                }
                ApplyEnabledSymbols(next);
            }
            else
            {
                List<string> next = new List<string>(current);
                next.Add(symbol);
                ApplyEnabledSymbols(next);
            }
        }

        private void ResetDefaultSymbols()
        {
            ApplyEnabledSymbols(BasisCatalog.DefaultSymbols);
        }

        private static bool StringListsEqual(List<string> a, List<string> b)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }

        private void ApplyEnabledSymbols(IEnumerable<string> nextRaw)
        {
            List<string> prevAll = _settings.GetEnabledSymbols();
            List<string> nextAll = BasisCatalog.NormalizeEnabled(nextRaw);
            if (StringListsEqual(prevAll, nextAll))
            {
                SyncSymbolMenuChecks();
                return;
            }

            List<string> prevIndex = GetEnabledIndexSymbols();
            bool prevIron = IsIronEnabled();
            bool prevMeal = IsMealEnabled();

            _settings.SetEnabledSymbols(nextAll);
            SettingsStore.Save(_settings);
            SyncSymbolMenuChecks();

            List<string> nextIndex = GetEnabledIndexSymbols();
            bool nextIron = IsIronEnabled();
            bool nextMeal = IsMealEnabled();
            bool indexChanged = !StringListsEqual(prevIndex, nextIndex);

            if (nextIndex.Count == 0)
            {
                if (prevIndex.Count > 0)
                {
                    _indexGeneration++;
                    _indexTimer.Stop();
                    _lastIndexView = null;
                    _pendingCalendarRefreshIndex = false;
                    _indexEngine.InvalidateView();
                }
            }
            else if (indexChanged)
            {
                _indexGeneration++;
                _indexTimer.Stop();
                _indexEngine.InvalidateView();
            }

            if (prevIron && !nextIron)
            {
                _ironGeneration++;
                _ironTimer.Stop();
                _lastIronResult = null;
                _pendingCalendarRefreshIron = false;
                _ironEngine.InvalidateView();
            }
            else if (!prevIron && nextIron)
            {
                _ironGeneration++;
                _ironTimer.Stop();
                _ironEngine.InvalidateView();
            }

            if (prevMeal && !nextMeal)
            {
                _mealGeneration++;
                _mealTimer.Stop();
                _lastMealResult = null;
                _pendingCalendarRefreshMeal = false;
                _mealEngine.InvalidateView();
            }
            else if (!prevMeal && nextMeal)
            {
                _mealGeneration++;
                _mealTimer.Stop();
                _mealEngine.InvalidateView();
            }

            RenderTable();

            if (indexChanged && nextIndex.Count > 0)
                TriggerIndexFetch(false);
            if (!prevIron && nextIron)
                TriggerIronFetch(false);
            if (!prevMeal && nextMeal)
                TriggerMealFetch(false);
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
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.55) value = 0.55;
            if (value > 1.0) value = 1.0;
            _settings.Opacity = value;
            ApplyWindowOpacity(new WindowInteropHelper(this).Handle, value);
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
            _mealTimer.Stop();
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
