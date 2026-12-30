using System;
using System.Collections.Generic;
using System.Linq;

namespace DesktopWidgetApp
{
    // Method: snapping and snapped-group behaviour, all in physical screen pixels.
    //   Moving:   while a widget is dragged its edges are pulled to the edges of other widgets and of the screen (within a few pixels).
    //             Every widget in the same group moves with it by the same amount.
    //   Snapping: when a drag ends, any widget (or group) whose edge now touches the edge of another is joined into one group.
    //             A group is just a shared GroupId stored in each widget's config. Alt+drag or "Detach from group" takes one widget out.
    //   Resizing: dragging an edge of a grouped widget moves the same edge on every group member that shares it: a neighbour touching that edge
    //             (side by side, or stacked) has its touching edge moved, and a member whose own edge lines up with it (same side) is
    //             resized the same way, so a snapped row or column grows and shrinks as one piece. Widgets stay at their minimum size at least.
    //   Windows runs the actual drag and resize; this only adjusts the rectangle Windows proposes (WM_MOVING / WM_SIZING) and moves the others.
    internal static class SnapManager
    {
        private const int SnapPixels = 14;        // at 96 dpi; scaled with the window's display scaling
        private const int Touch = 3;              // two edges closer than this count as touching / lined up

        private static readonly List<WidgetWindow> All = new List<WidgetWindow>();
        private static readonly Dictionary<WidgetWindow, RECT> Start = new Dictionary<WidgetWindow, RECT>();
        private static List<WidgetWindow> _members = new List<WidgetWindow>();
        private static List<WidgetWindow> _others = new List<WidgetWindow>();
        private static bool _raising;

        public static void Register(WidgetWindow w) { if (!All.Contains(w)) All.Add(w); }
        public static void Unregister(WidgetWindow w) { All.Remove(w); }

        public static List<WidgetWindow> GroupOf(WidgetWindow w)
        {
            if (string.IsNullOrEmpty(w.Config.GroupId)) return new List<WidgetWindow> { w };
            return All.Where(o => o.Config.GroupId == w.Config.GroupId).ToList();
        }

        // Clicking one widget of a group brings the rest of the group to the front too (without taking focus).
        public static void RaiseGroup(WidgetWindow w)
        {
            if (_raising || string.IsNullOrEmpty(w.Config.GroupId)) return;
            _raising = true;
            try
            {
                foreach (var o in GroupOf(w))
                    if (o != w && o.Handle != IntPtr.Zero)
                        Native.SetWindowPos(o.Handle, IntPtr.Zero, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
            finally { _raising = false; }
        }

        // ── start of a drag or resize ─────────────────────────────────────────────

        public static void Begin(WidgetWindow w, bool detach)
        {
            if (detach && !string.IsNullOrEmpty(w.Config.GroupId)) { w.Config.GroupId = null; Log.Write($"{w.Def.Id} detached (Alt-drag)"); }
            _members = GroupOf(w).Where(m => m.Handle != IntPtr.Zero).ToList();
            _others = All.Where(o => !_members.Contains(o) && o.Handle != IntPtr.Zero && o.IsVisible).ToList();
            Start.Clear();
            foreach (var m in _members.Concat(_others))
                if (Native.GetWindowRect(m.Handle, out RECT r)) Start[m] = r;
        }

        // ── moving ────────────────────────────────────────────────────────────────

        public static void Moving(WidgetWindow w, ref RECT r)
        {
            if (!Start.TryGetValue(w, out RECT s)) return;
            int dx = r.Left - s.Left, dy = r.Top - s.Top;
            ComputeSnap(w, dx, dy, out int sx, out int sy);
            dx += sx; dy += sy;
            r = s.Offset(dx, dy);
            foreach (var m in _members)
                if (m != w && Start.TryGetValue(m, out RECT ms))
                {
                    RECT t = ms.Offset(dx, dy);
                    Native.SetWindowPos(m.Handle, IntPtr.Zero, t.Left, t.Top, t.Width, t.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                }
        }

        private static void ComputeSnap(WidgetWindow w, int dx, int dy, out int snapX, out int snapY)
        {
            int tol = (int)Math.Round(SnapPixels * w.DpiScale);
            int bestX = int.MaxValue, bestY = int.MaxValue;
            void CandX(int d) { if (Math.Abs(d) <= tol && Math.Abs(d) < Math.Abs(bestX == int.MaxValue ? int.MaxValue : bestX)) bestX = d; }
            void CandY(int d) { if (Math.Abs(d) <= tol && Math.Abs(d) < Math.Abs(bestY == int.MaxValue ? int.MaxValue : bestY)) bestY = d; }

            foreach (var m in _members)
            {
                if (!Start.TryGetValue(m, out RECT ms)) continue;
                RECT mr = ms.Offset(dx, dy);
                foreach (var o in _others)
                {
                    RECT or = Start[o];
                    // beside another widget (needs some vertical overlap), or lined up with its left / right edge
                    if (Overlap(mr.Top - tol, mr.Bottom + tol, or.Top, or.Bottom) > 0)
                    {
                        CandX(or.Right - mr.Left); CandX(or.Left - mr.Right);
                        CandX(or.Left - mr.Left); CandX(or.Right - mr.Right);
                    }
                    // above or below another widget (needs some horizontal overlap), or lined up with its top / bottom edge
                    if (Overlap(mr.Left - tol, mr.Right + tol, or.Left, or.Right) > 0)
                    {
                        CandY(or.Bottom - mr.Top); CandY(or.Top - mr.Bottom);
                        CandY(or.Top - mr.Top); CandY(or.Bottom - mr.Bottom);
                    }
                }
                // the edges of the screen's usable area
                RECT wa = Native.WorkAreaOf(m.Handle);
                CandX(wa.Left - mr.Left); CandX(wa.Right - mr.Right);
                CandY(wa.Top - mr.Top); CandY(wa.Bottom - mr.Bottom);
            }
            snapX = bestX == int.MaxValue ? 0 : bestX;
            snapY = bestY == int.MaxValue ? 0 : bestY;
        }

        private static int Overlap(int a1, int a2, int b1, int b2) => Math.Min(a2, b2) - Math.Max(a1, b1);

        // ── resizing ──────────────────────────────────────────────────────────────

        private struct Effect { public WidgetWindow Window; public char Edge; public char Var; }    // Edge: which side of the member moves; Var: which dragged side drives it

        public static void Sizing(WidgetWindow w, int side, ref RECT r)
        {
            if (_members.Count <= 1 || !Start.TryGetValue(w, out RECT s)) return;
            var d = new Dictionary<char, int> { ['L'] = r.Left - s.Left, ['R'] = r.Right - s.Right, ['T'] = r.Top - s.Top, ['B'] = r.Bottom - s.Bottom };
            if (d.Values.All(v => v == 0)) return;

            // which members' edges follow which edge of the dragged widget
            var effects = new List<Effect>();
            foreach (var m in _members)
            {
                if (m == w || !Start.TryGetValue(m, out RECT ms)) continue;
                if (Math.Abs(ms.Right - s.Right) <= Touch) effects.Add(new Effect { Window = m, Edge = 'R', Var = 'R' });
                if (Math.Abs(ms.Left - s.Right) <= Touch) effects.Add(new Effect { Window = m, Edge = 'L', Var = 'R' });
                if (Math.Abs(ms.Left - s.Left) <= Touch) effects.Add(new Effect { Window = m, Edge = 'L', Var = 'L' });
                if (Math.Abs(ms.Right - s.Left) <= Touch) effects.Add(new Effect { Window = m, Edge = 'R', Var = 'L' });
                if (Math.Abs(ms.Bottom - s.Bottom) <= Touch) effects.Add(new Effect { Window = m, Edge = 'B', Var = 'B' });
                if (Math.Abs(ms.Top - s.Bottom) <= Touch) effects.Add(new Effect { Window = m, Edge = 'T', Var = 'B' });
                if (Math.Abs(ms.Top - s.Top) <= Touch) effects.Add(new Effect { Window = m, Edge = 'T', Var = 'T' });
                if (Math.Abs(ms.Bottom - s.Top) <= Touch) effects.Add(new Effect { Window = m, Edge = 'B', Var = 'T' });
            }

            // keep every affected member at least its minimum size: limit how far each dragged edge may move
            foreach (char v in new[] { 'L', 'R', 'T', 'B' })
            {
                if (d[v] == 0) continue;
                int lo = int.MinValue, hi = int.MaxValue;
                foreach (var e in effects.Where(x => x.Var == v))
                {
                    RECT ms = Start[e.Window];
                    bool horizontal = e.Edge == 'L' || e.Edge == 'R';
                    int size = horizontal ? ms.Width : ms.Height;
                    int min = horizontal ? (int)Math.Ceiling(e.Window.MinWidth * e.Window.DpiScale) : (int)Math.Ceiling(e.Window.MinHeight * e.Window.DpiScale);
                    int sign = (e.Edge == 'R' || e.Edge == 'B') ? 1 : -1;           // right / bottom edge moving outward grows the member; left / top shrinks it
                    if (sign > 0) lo = Math.Max(lo, min - size); else hi = Math.Min(hi, size - min);
                }
                if (lo <= hi) d[v] = Math.Max(lo, Math.Min(hi, d[v]));
            }

            r = new RECT(s.Left + d['L'], s.Top + d['T'], s.Right + d['R'], s.Bottom + d['B']);
            foreach (var grp in effects.GroupBy(e => e.Window))
            {
                RECT t = Start[grp.Key];
                foreach (var e in grp)
                {
                    int delta = d[e.Var];
                    switch (e.Edge) { case 'L': t.Left += delta; break; case 'R': t.Right += delta; break; case 'T': t.Top += delta; break; case 'B': t.Bottom += delta; break; }
                }
                Native.SetWindowPos(grp.Key.Handle, IntPtr.Zero, t.Left, t.Top, t.Width, t.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            }
        }

        // ── end of a drag or resize ───────────────────────────────────────────────

        public static void End(WidgetWindow w)
        {
            foreach (var m in _members.Concat(_others)) m.SaveBounds();

            // join groups whose edges now touch
            var groupMembers = _members.Count > 0 ? _members : new List<WidgetWindow> { w };
            foreach (var a in groupMembers)
                foreach (var b in _others)
                {
                    if (!a.IsVisible || !b.IsVisible) continue;
                    if (!Native.GetWindowRect(a.Handle, out RECT ar) || !Native.GetWindowRect(b.Handle, out RECT br)) continue;
                    if (Touching(ar, br)) Join(a, b);
                }
            Start.Clear(); _members.Clear(); _others.Clear();
            WidgetManager.SaveSettings();
        }

        private static bool Touching(RECT a, RECT b)
        {
            const int minOverlap = 12;
            bool besides = (Math.Abs(a.Right - b.Left) <= Touch || Math.Abs(a.Left - b.Right) <= Touch) && Overlap(a.Top, a.Bottom, b.Top, b.Bottom) >= minOverlap;
            bool stacked = (Math.Abs(a.Bottom - b.Top) <= Touch || Math.Abs(a.Top - b.Bottom) <= Touch) && Overlap(a.Left, a.Right, b.Left, b.Right) >= minOverlap;
            return besides || stacked;
        }

        private static void Join(WidgetWindow a, WidgetWindow b)
        {
            string ga = a.Config.GroupId, gb = b.Config.GroupId;
            if (!string.IsNullOrEmpty(ga) && ga == gb) return;
            string id = !string.IsNullOrEmpty(ga) ? ga : (!string.IsNullOrEmpty(gb) ? gb : Guid.NewGuid().ToString("N").Substring(0, 8));
            // everything that was in either group (including widgets that are closed right now) ends up in the one group
            foreach (var c in WidgetManager.Settings.Widgets)
                if (c == a.Config || c == b.Config || (!string.IsNullOrEmpty(ga) && c.GroupId == ga) || (!string.IsNullOrEmpty(gb) && c.GroupId == gb))
                    c.GroupId = id;
            Log.Write($"snapped {a.Def.Id} + {b.Def.Id} into group {id}");
        }
    }
}
