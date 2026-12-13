using System;
using System.Collections.Generic;
using System.Drawing;

internal static class Layout
{
    // A resize keeps an opposing edge fixed. A move can also change size
    // when crossing displays with different scale factors.
    internal static bool ShouldFit(IntPtr source, IntPtr destination, Rectangle before,
        Rectangle after, bool shift, bool buttonDown)
    {
        if (source == IntPtr.Zero || destination == IntPtr.Zero || source == destination ||
            shift || buttonDown || before == after) return false;
        bool fixedX = before.Left == after.Left || before.Right == after.Right;
        bool fixedY = before.Top == after.Top || before.Bottom == after.Bottom;
        return !(fixedX && fixedY);
    }

    // All blockers have already been clipped to the destination work area.
    // Sweep from each possible left edge. At each right edge, the union
    // of the occupied vertical intervals leaves the available gaps.
    internal static Rectangle Find(Rectangle work, List<Rectangle> blockers,
        Point pointer, Size minimum)
    {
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
        return best;
    }
}
