using Brutal.Numerics;
using Torpedia;

namespace BAD;

/// <summary>Where the drone fits: open water, clear of rock, wrecks, ports and the vessel. And the way round them.</summary>
internal static class Water
{
    private const float HALF_WIDTH = 0.8f, HALF_HEIGHT = 0.42f, STEP = 0.25f;

    internal static float Distance(float2 a, float2 b) => (b - a).Length();

    internal static float Roof => GameManager.SurfacePosition - 0.6f;

    internal static bool Fits(float2 at)
    {
        for (int i = 0; i < 5; i++)
        {
            float2 corner = i == 0 ? at : at + new float2((i & 1) == 0 ? HALF_WIDTH : -HALF_WIDTH, i > 2 ? HALF_HEIGHT : -HALF_HEIGHT);
            if (!SwimGrid.IsClearOfTerrain(SwimGrid.CellOf(corner)))
            {
                return false;
            }
        }
        foreach (GridBase grid in GridBaseHandler.AllGridBases)
        {
            if (grid.IsDestroying || !IsNear(grid, at))
            {
                continue;
            }
            for (int i = 0; i < 5; i++)
            {
                float2 corner = i == 0 ? at : at + new float2((i & 1) == 0 ? HALF_WIDTH : -HALF_WIDTH, i > 2 ? HALF_HEIGHT : -HALF_HEIGHT);
                if (IsSolid(grid, corner))
                {
                    return false;
                }
            }
        }
        return true;
    }

    /// <summary>Is there water at one point? For the nose, which sticks out of the box of the body.</summary>
    internal static bool IsOpen(float2 at)
    {
        if (!SwimGrid.IsClearOfTerrain(SwimGrid.CellOf(at)))
        {
            return false;
        }
        foreach (GridBase grid in GridBaseHandler.AllGridBases)
        {
            if (!grid.IsDestroying && IsNear(grid, at) && IsSolid(grid, at))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Can it swim that way so far, nose included?</summary>
    internal static bool IsClear(float2 from, float angle, float far)
    {
        float2 ahead = new(MathF.Cos(angle), MathF.Sin(angle));
        for (float at = MathF.Min(0.5f, far); ; at = MathF.Min(at + 0.5f, far))
        {
            float2 there = from + ahead * at;
            if (there.Y > Roof + 0.3f && ahead.Y > 0f || !Fits(there) || !IsOpen(there + ahead * NOSE))
            {
                return false;
            }
            if (at >= far)
            {
                return true;
            }
        }
    }

    /// <summary>From the middle of the drone to the tip of its jaws.</summary>
    internal const float NOSE = 1.15f;

    /// <summary>In a room of the vessel, or in its hull.</summary>
    internal static bool IsInVessel(float2 at) => GameManager.PlayerSubmarine is { } vessel && IsSolid(vessel, at);

    /// <summary>One step. It slides along what stops it, and is pushed out when the vessel has moved over it.</summary>
    internal static float2 Move(float2 from, float2 to)
    {
        if (!Fits(from))
        {
            return PushedOut(from);
        }
        int steps = Math.Max(1, (int)MathF.Ceiling(Distance(from, to) / STEP));
        float2 step = (to - from) / steps, at = from;
        for (int i = 0; i < steps; i++)
        {
            float2 level = new(at.X + step.X, at.Y), upright = new(at.X, at.Y + step.Y);
            if (Fits(at + step))
            {
                at += step;
            }
            else if (step.X != 0f && Fits(level))
            {
                at = level;
            }
            else if (step.Y != 0f && Fits(upright))
            {
                at = upright;
            }
            else
            {
                return at;
            }
        }
        return at;
    }

    private static float2 PushedOut(float2 at)
    {
        for (float away = 0.1f; away < 8f; away += 0.15f)
        {
            for (int i = 0; i < 16; i++)
            {
                (float sin, float cos) = MathF.SinCos(i * MathF.PI / 8f);
                float2 there = at + new float2(cos, sin) * away;
                if (Fits(there))
                {
                    return there;
                }
            }
        }
        return at;
    }

    internal static bool IsStraight(float2 from, float2 to)
    {
        float far = Distance(from, to);
        int steps = Math.Max(1, (int)MathF.Ceiling(far / 0.5f));
        for (int i = 1; i < steps; i++)
        {
            // The last metre is the prey's own place: it can be against the rock.
            float2 at = from + (to - from) * ((float)i / steps);
            if (Distance(at, to) > 1.2f && !Fits(at))
            {
                return false;
            }
        }
        return true;
    }

    private const int MOST_CELLS = 5000;
    private static readonly PriorityQueue<Grid2, float> Open = new();
    private static readonly Dictionary<(int X, int Y), ((int X, int Y) From, float Cost)> Seen = [];
    private static readonly Dictionary<(int X, int Y), bool> Free = [];

    /// <summary>The way round what is in between, as places to pass by, the last one being the goal. False when there is none.</summary>
    internal static bool FindWay(float2 from, float2 to, float2 centre, float reach, List<float2> way)
    {
        way.Clear();
        Open.Clear();
        Seen.Clear();
        Free.Clear();
        Grid2 start = SwimGrid.CellOf(from), goal = SwimGrid.CellOf(to);
        Seen[(start.x, start.y)] = ((start.x, start.y), 0f);
        Open.Enqueue(start, 0f);
        (int X, int Y)? end = null;
        while (Open.TryDequeue(out Grid2 cell, out _) && Seen.Count < MOST_CELLS)
        {
            if (Math.Abs(cell.x - goal.x) <= 1 && Math.Abs(cell.y - goal.y) <= 1)
            {
                end = (cell.x, cell.y);
                break;
            }
            float cost = Seen[(cell.x, cell.y)].Cost;
            for (int i = 0; i < 9; i++)
            {
                int dx = i % 3 - 1, dy = i / 3 - 1;
                Grid2 next = new(cell.x + dx, cell.y + dy);
                float2 middle = SwimGrid.Centre(next);
                if ((dx == 0 && dy == 0) || Distance(middle, centre) > reach || middle.Y > Roof || !IsFree(next)
                    || (dx != 0 && dy != 0 && (!IsFree(new Grid2(cell.x + dx, cell.y)) || !IsFree(new Grid2(cell.x, cell.y + dy)))))
                {
                    continue;
                }
                float there = cost + (dx != 0 && dy != 0 ? 1.4142f : 1f);
                if (Seen.TryGetValue((next.x, next.y), out var had) && had.Cost <= there)
                {
                    continue;
                }
                Seen[(next.x, next.y)] = ((cell.x, cell.y), there);
                Open.Enqueue(next, there + Distance(middle, to));
            }
        }
        if (end is not { } at)
        {
            return false;
        }
        way.Add(to);
        while (at != (start.x, start.y))
        {
            way.Add(new float2(at.X + 0.5f, at.Y + 0.5f));
            at = Seen[at].From;
        }
        way.Reverse();
        return true;
    }

    private static bool IsFree(Grid2 cell)
    {
        if (!Free.TryGetValue((cell.x, cell.y), out bool free))
        {
            free = Fits(SwimGrid.Centre(cell));
            Free[(cell.x, cell.y)] = free;
        }
        return free;
    }

    private static bool IsNear(GridBase grid, float2 at)
    {
        float2 corner = grid.Transform.Position;
        float2 size = grid.GridSize;
        return at.X > corner.X - 2f && at.X < corner.X + size.X + 2f && at.Y > corner.Y - 2f && at.Y < corner.Y + size.Y + 2f;
    }

    private static bool IsSolid(GridBase grid, float2 at)
    {
        LocalGridCoord cell = grid.AsLocalPosition(new WorldPosition(at.X, at.Y));
        if (grid.IsOutOfBounds(cell))
        {
            return false;
        }
        if (ReferenceEquals(grid, GameManager.PlayerSubmarine) && grid.IsWithin(cell))
        {
            return true;
        }
        return grid.Exists(cell, out Hull hull) && !hull.IsHollow && hull is not Door { IsOpen: true };
    }
}
