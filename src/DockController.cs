using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BasisWidget
{
    public sealed class DockController
    {
        public const double SnapThreshold = 18.0;
        public const double PeekWidth = 6.0;
        public const double TriggerBand = 10.0;
        public const double LeaveMargin = 8.0;
        public const int RevealDelayMs = 120;
        public const int HideDelayMs = 450;
        public const int AnimationMs = 180;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT pt);

        public DockEdge Edge { get; private set; }
        public bool IsHidden { get; private set; }
        public bool Pinned { get; private set; }
        public bool IsDragging { get; private set; }
        public bool MenuOpen { get; set; }
        public Rect ShownRect { get; private set; }

        private long _revealSinceTick = -1;
        private long _hideSinceTick = -1;
        private long _graceUntilTick = 0;

        public DockController(DockEdge initialEdge, bool pinned)
        {
            Edge = initialEdge;
            Pinned = pinned;
            IsHidden = false;
            SetGracePeriodMs(3000);
        }

        public void SetGracePeriodMs(int ms)
        {
            _graceUntilTick = MonotonicClock.ElapsedMs + ms;
        }

        public void SetShownRect(Rect rect)
        {
            ShownRect = rect;
        }

        public void SetPinned(bool pinned, Window window, Action<DockEdge, bool> setPeek)
        {
            Pinned = pinned;
            ClearTimers();
            if (Pinned && Edge != DockEdge.None && IsHidden)
            {
                Reveal(window, setPeek);
            }
        }

        public void ForceDock(DockEdge edge, Rect shownRect)
        {
            ClearTimers();
            Edge = edge;
            IsHidden = false;
            ShownRect = shownRect;
        }

        public void OnDragStart(Window window, Action<DockEdge, bool> setPeek)
        {
            IsDragging = true;
            ClearTimers();
            StopAnimation(window);
            if (IsHidden)
            {
                IsHidden = false;
                setPeek(Edge, false);
            }
        }

        public void OnDragMove(Window window, double left, double top)
        {
            window.Left = left;
            window.Top = top;
            ShownRect = new Rect(left, top, window.ActualWidth > 0 ? window.ActualWidth : window.Width,
                window.ActualHeight > 0 ? window.ActualHeight : window.Height);
        }

        public Rect OnDragEnd(Window window, Action<DockEdge, bool> setPeek)
        {
            IsDragging = false;
            ClearTimers();
            Rect current = new Rect(window.Left, window.Top,
                window.ActualWidth > 0 ? window.ActualWidth : window.Width,
                window.ActualHeight > 0 ? window.ActualHeight : window.Height);
            List<Rect> screens = GetAllScreenWorkAreasDip(window);
            Rect screen = FindScreenForRect(current, screens);

            DockEdge detected = DetectEdge(current, screen, screens);
            Edge = detected;
            IsHidden = false;
            setPeek(Edge, false);

            Rect target = ComputeShownRect(current, screen, Edge);
            ShownRect = target;
            AnimateTo(window, target.Left, target.Top);
            return target;
        }

        public bool Reveal(Window window, Action<DockEdge, bool> setPeek)
        {
            ClearTimers();
            if (Edge == DockEdge.None || !IsHidden) return false;
            IsHidden = false;
            setPeek(Edge, false);
            AnimateTo(window, ShownRect.Left, ShownRect.Top);
            return true;
        }

        public void UpdateSize(Window window, double newWidth, double newHeight)
        {
            List<Rect> screens = GetAllScreenWorkAreasDip(window);
            Rect baseRect = ShownRect.Width > 0 ? ShownRect : new Rect(window.Left, window.Top, newWidth, newHeight);
            Rect screen = FindScreenForRect(baseRect, screens);

            double clampedW = Math.Min(Math.Max(newWidth, 380.0), Math.Max(380.0, screen.Width - 16.0));
            double clampedH = Math.Min(Math.Max(newHeight, 220.0), Math.Max(220.0, screen.Height - 24.0));
            if (Math.Abs(clampedW - baseRect.Width) <= 1.5 && Math.Abs(clampedH - baseRect.Height) <= 1.5)
                return;

            Rect nextShown = ComputeShownRect(new Rect(baseRect.Left, baseRect.Top, clampedW, clampedH), screen, Edge);
            ShownRect = nextShown;
            StopAnimation(window);
            window.Width = nextShown.Width;
            window.Height = nextShown.Height;
            if (IsHidden && Edge != DockEdge.None)
            {
                Rect hidden = ComputeHiddenRect(nextShown, screen, Edge);
                window.Left = hidden.Left;
                window.Top = hidden.Top;
            }
            else
            {
                window.Left = nextShown.Left;
                window.Top = nextShown.Top;
            }
        }

        /// <summary>返回 "reveal" | "hide" | null</summary>
        public string OnTick(Window window, Action<DockEdge, bool> setPeek)
        {
            if (!window.IsVisible || Edge == DockEdge.None || IsDragging || MenuOpen)
            {
                ClearTimers();
                return null;
            }

            long now = MonotonicClock.ElapsedMs;
            if (!IsHidden && now < _graceUntilTick)
            {
                ClearTimers();
                return null;
            }

            if (Pinned)
            {
                ClearTimers();
                if (IsHidden)
                {
                    Reveal(window, setPeek);
                    return "reveal";
                }
                return null;
            }

            Point cursor = GetCursorPosDip(window);
            List<Rect> screens = GetAllScreenWorkAreasDip(window);
            Rect screen = FindScreenForRect(ShownRect, screens);

            if (IsHidden)
            {
                _hideSinceTick = -1;
                Rect trigger = ComputeTriggerRect(ShownRect, screen, Edge);
                if (ContainsWithMargin(trigger, cursor, 2.0))
                {
                    if (_revealSinceTick < 0) _revealSinceTick = now;
                    if (now - _revealSinceTick >= RevealDelayMs)
                    {
                        ClearTimers();
                        IsHidden = false;
                        setPeek(Edge, false);
                        AnimateTo(window, ShownRect.Left, ShownRect.Top);
                        return "reveal";
                    }
                }
                else
                {
                    _revealSinceTick = -1;
                }
                return null;
            }
            else
            {
                _revealSinceTick = -1;
                if (ContainsWithMargin(ShownRect, cursor, LeaveMargin))
                {
                    _hideSinceTick = -1;
                    return null;
                }
                if (_hideSinceTick < 0) _hideSinceTick = now;
                if (now - _hideSinceTick >= HideDelayMs)
                {
                    ClearTimers();
                    IsHidden = true;
                    Rect hidden = ComputeHiddenRect(ShownRect, screen, Edge);
                    setPeek(Edge, true);
                    AnimateTo(window, hidden.Left, hidden.Top);
                    return "hide";
                }
                return null;
            }
        }

        private void ClearTimers()
        {
            _revealSinceTick = -1;
            _hideSinceTick = -1;
        }

        private static bool ContainsWithMargin(Rect r, Point p, double m)
        {
            return p.X >= r.Left - m && p.X <= r.Right + m && p.Y >= r.Top - m && p.Y <= r.Bottom + m;
        }

        public static List<Rect> GetAllScreenWorkAreasDip(Window window)
        {
            Matrix transform = Matrix.Identity;
            PresentationSource src = PresentationSource.FromVisual(window);
            if (src != null && src.CompositionTarget != null)
            {
                transform = src.CompositionTarget.TransformFromDevice;
            }

            List<Rect> list = new List<Rect>();
            Screen[] all = Screen.AllScreens;
            for (int i = 0; i < all.Length; i++)
            {
                System.Drawing.Rectangle wa = all[i].WorkingArea;
                Point tl = transform.Transform(new Point(wa.Left, wa.Top));
                Point br = transform.Transform(new Point(wa.Right, wa.Bottom));
                list.Add(new Rect(tl, br));
            }
            if (list.Count == 0)
            {
                list.Add(SystemParameters.WorkArea);
            }
            return list;
        }

        public static Rect FindScreenForRect(Rect r, List<Rect> screens)
        {
            Point center = new Point(r.Left + r.Width / 2.0, r.Top + r.Height / 2.0);
            for (int i = 0; i < screens.Count; i++)
            {
                if (screens[i].Contains(center)) return screens[i];
            }
            double bestArea = -1;
            Rect best = screens[0];
            for (int i = 0; i < screens.Count; i++)
            {
                Rect inter = Rect.Intersect(r, screens[i]);
                double area = inter.IsEmpty ? 0 : inter.Width * inter.Height;
                if (area > bestArea)
                {
                    bestArea = area;
                    best = screens[i];
                }
            }
            return best;
        }

        private static Point GetCursorPosDip(Window window)
        {
            POINT pt;
            GetCursorPos(out pt);
            PresentationSource src = PresentationSource.FromVisual(window);
            if (src != null && src.CompositionTarget != null)
            {
                return src.CompositionTarget.TransformFromDevice.Transform(new Point(pt.X, pt.Y));
            }
            return new Point(pt.X, pt.Y);
        }

        private static bool HasAdjacentScreen(Rect screen, List<Rect> all, DockEdge edge)
        {
            const double seam = 14.0;
            for (int i = 0; i < all.Count; i++)
            {
                Rect other = all[i];
                if (other == screen) continue;
                if (edge == DockEdge.Left)
                {
                    bool vOverlap = Math.Min(screen.Bottom, other.Bottom) > Math.Max(screen.Top, other.Top);
                    if (vOverlap && Math.Abs(other.Right - screen.Left) <= seam) return true;
                }
                else if (edge == DockEdge.Right)
                {
                    bool vOverlap = Math.Min(screen.Bottom, other.Bottom) > Math.Max(screen.Top, other.Top);
                    if (vOverlap && Math.Abs(other.Left - screen.Right) <= seam) return true;
                }
                else if (edge == DockEdge.Top)
                {
                    bool hOverlap = Math.Min(screen.Right, other.Right) > Math.Max(screen.Left, other.Left);
                    if (hOverlap && Math.Abs(other.Bottom - screen.Top) <= seam) return true;
                }
            }
            return false;
        }

        private static DockEdge DetectEdge(Rect window, Rect screen, List<Rect> all)
        {
            bool nearLeft = (window.Left - screen.Left) <= SnapThreshold && !HasAdjacentScreen(screen, all, DockEdge.Left);
            bool nearRight = (screen.Right - window.Right) <= SnapThreshold && !HasAdjacentScreen(screen, all, DockEdge.Right);
            if (nearLeft && nearRight)
                return (window.Left - screen.Left) <= (screen.Right - window.Right) ? DockEdge.Left : DockEdge.Right;
            if (nearLeft) return DockEdge.Left;
            if (nearRight) return DockEdge.Right;

            bool nearTop = (window.Top - screen.Top) <= SnapThreshold && !HasAdjacentScreen(screen, all, DockEdge.Top);
            if (nearTop) return DockEdge.Top;
            return DockEdge.None;
        }

        public static Rect ClampToScreen(Rect w, Rect s)
        {
            double maxX = Math.Max(s.Left, s.Right - w.Width);
            double maxY = Math.Max(s.Top, s.Bottom - w.Height);
            double x = Math.Min(Math.Max(w.Left, s.Left), maxX);
            double y = Math.Min(Math.Max(w.Top, s.Top), maxY);
            return new Rect(x, y, w.Width, w.Height);
        }

        public static Rect ComputeShownRect(Rect w, Rect s, DockEdge edge)
        {
            Rect c = ClampToScreen(w, s);
            if (edge == DockEdge.Left) return new Rect(s.Left, c.Top, w.Width, w.Height);
            if (edge == DockEdge.Right) return new Rect(Math.Max(s.Left, s.Right - w.Width), c.Top, w.Width, w.Height);
            if (edge == DockEdge.Top) return new Rect(c.Left, s.Top, w.Width, w.Height);
            return c;
        }

        public static Rect ComputeHiddenRect(Rect shown, Rect s, DockEdge edge)
        {
            if (edge == DockEdge.Left) return new Rect(s.Left - shown.Width + PeekWidth, shown.Top, shown.Width, shown.Height);
            if (edge == DockEdge.Right) return new Rect(s.Right - PeekWidth, shown.Top, shown.Width, shown.Height);
            if (edge == DockEdge.Top) return new Rect(shown.Left, s.Top - shown.Height + PeekWidth, shown.Width, shown.Height);
            return shown;
        }

        public static Rect ComputeTriggerRect(Rect shown, Rect s, DockEdge edge)
        {
            if (edge == DockEdge.Left) return new Rect(s.Left, shown.Top, TriggerBand, shown.Height);
            if (edge == DockEdge.Right) return new Rect(s.Right - TriggerBand, shown.Top, TriggerBand, shown.Height);
            if (edge == DockEdge.Top) return new Rect(shown.Left, s.Top, shown.Width, TriggerBand);
            return shown;
        }

        private static void StopAnimation(Window window)
        {
            double curLeft = window.Left;
            double curTop = window.Top;
            window.BeginAnimation(Window.LeftProperty, null);
            window.BeginAnimation(Window.TopProperty, null);
            window.Left = curLeft;
            window.Top = curTop;
        }

        public static void AnimateTo(Window window, double targetLeft, double targetTop)
        {
            StopAnimation(window);
            if (Math.Abs(window.Left - targetLeft) < 0.5 && Math.Abs(window.Top - targetTop) < 0.5)
            {
                window.Left = targetLeft;
                window.Top = targetTop;
                return;
            }
            Duration dur = new Duration(TimeSpan.FromMilliseconds(AnimationMs));
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            DoubleAnimation animX = new DoubleAnimation(window.Left, targetLeft, dur) { EasingFunction = ease };
            DoubleAnimation animY = new DoubleAnimation(window.Top, targetTop, dur) { EasingFunction = ease };
            animX.Completed += delegate
            {
                window.BeginAnimation(Window.LeftProperty, null);
                window.Left = targetLeft;
            };
            animY.Completed += delegate
            {
                window.BeginAnimation(Window.TopProperty, null);
                window.Top = targetTop;
            };
            window.BeginAnimation(Window.LeftProperty, animX);
            window.BeginAnimation(Window.TopProperty, animY);
        }
    }
}
