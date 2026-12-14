using System;
using System.Collections.Generic;
using System.Drawing;

internal static class Layout
{
    internal static bool Enabled(IntPtr source, IntPtr destination, bool force, bool skip, bool auto = true)
    {
        return !skip && source != IntPtr.Zero && destination != IntPtr.Zero &&
               ((source != destination && auto) || force);
    }

    // A resize keeps an opposing edge fixed, even when the cursor crosses screens.
    internal static bool Moved(Rectangle before, Rectangle after)
    {
        bool fixedX = before.Left == after.Left || before.Right == after.Right;
        bool fixedY = before.Top == after.Top || before.Bottom == after.Bottom;
        return !(fixedX && fixedY);
    }

    internal static Rectangle PlanDrop(Rectangle work, List<Rectangle> blockers,
        Point pointer, Size minimum, List<Rectangle> options, int spacing,
        Rectangle frame, bool maximizedBackground)
    {
        if (!maximizedBackground || blockers.Count != 0 || work.IsEmpty || frame.IsEmpty)
            return Find(work, blockers, pointer, minimum, options, spacing);

        // Use the size Windows has already chosen on the target display (including DPI).
        int width = Math.Min(frame.Width, work.Width);
        int height = Math.Min(frame.Height, work.Height);
        var position = new Rectangle(
            Math.Max(work.Left, Math.Min(frame.Left, work.Right - width)),
            Math.Max(work.Top, Math.Min(frame.Top, work.Bottom - height)), width, height);
        if (options != null)
        {
            Find(work, blockers, pointer, minimum, options, spacing);
            bool fullSizeOffered = options.Remove(work);
            options.Remove(position);
            options.Insert(0, position);
            if (fullSizeOffered && work != position) options.Add(work);
        }
        return position;
    }


    // All blockers have already been clipped to the destination work area.
    // Sweep from each possible left edge. At each right edge, the union
    // of the occupied vertical intervals leaves the available gaps.
    internal static Rectangle Find(Rectangle work, List<Rectangle> blockers,
        Point pointer, Size minimum, List<Rectangle> options = null, int spacing = 0)
    {
        // Only expand blockers. Monitor edges stay flush with the work area.
        if (spacing > 0)
            blockers = blockers.ConvertAll(r => Rectangle.Intersect(work, Rectangle.Inflate(r,spacing,spacing)));
        var lefts = new SortedSet<int> { work.Left };
        var rights = new SortedSet<int> { work.Right };
        foreach (Rectangle b in blockers)
        {
            lefts.Add(b.Right);
            rights.Add(b.Left);
        }
        blockers.Sort((a, b) => a.Top.CompareTo(b.Top));
        Rectangle best = Rectangle.Empty;
        long bestArea = 0, bestDistance = long.MaxValue;
        foreach (int left in lefts)
        foreach (int right in rights)
        {
            if (right - left < minimum.Width) continue;
            int top = work.Top;
            for (int i = 0; i <= blockers.Count; i++)
            {
                Rectangle b = i == blockers.Count ? Rectangle.Empty : blockers[i];
                if (i < blockers.Count && (b.Right <= left || b.Left >= right || b.Bottom <= top))
                    continue;
                int bottom = i == blockers.Count ? work.Bottom : b.Top;
                if (bottom - top >= minimum.Height)
                {
                    var gap = Rectangle.FromLTRB(left, top, right, bottom);
                    if (options != null) options.Add(gap);
                    long dx = Math.Max(0, Math.Max(left - pointer.X, pointer.X - right + 1));
                    long dy = Math.Max(0, Math.Max(top - pointer.Y, pointer.Y - bottom + 1));
                    long distance = dx * dx + dy * dy;
                    long area = (long)gap.Width * gap.Height;
                    // Prefer a gap under the mouse, otherwise the nearest usable gap.
                    if (distance < bestDistance || (distance == bestDistance && area > bestArea))
                    {
                        best = gap;
                        bestArea = area;
                        bestDistance = distance;
                    }
                }
                top = Math.Max(top, b.Bottom);
                if (work.Bottom - top < minimum.Height) break;
            }
        }
        if (options != null)
        {
            // Retain maximal gaps only. The default choice is always first.
            options.Sort((a,b) => ((long)b.Width*b.Height).CompareTo((long)a.Width*a.Height));
            var ordered = new List<Rectangle>();
            if (!best.IsEmpty) ordered.Add(best);
            foreach (Rectangle candidate in options)
            {
                if (!ordered.Exists(r => r.Contains(candidate))) ordered.Add(candidate);
            }
            int mid = work.Left + work.Width / 2;
            var left = Rectangle.FromLTRB(work.Left, work.Top, mid-spacing/2, work.Bottom);
            var right = Rectangle.FromLTRB(mid+spacing-spacing/2, work.Top, work.Right, work.Bottom);
            foreach (Rectangle preset in new[] { pointer.X < mid ? left : right,
                                                 pointer.X < mid ? right : left, work })
                if (preset.Width >= minimum.Width && preset.Height >= minimum.Height &&
                    !ordered.Contains(preset)) ordered.Add(preset);
            options.Clear();
            options.AddRange(ordered);
        }
        return best;
    }
}
