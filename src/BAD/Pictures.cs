using Brutal.ImGuiApi;
using Brutal.Numerics;
using HarmonyLib;
using Torpedia;
using Torpedia.Compat;
using Torpedia.ModSystem;
using Torpedia.Rendering;
using Torpedia.Rendering.Lighting;
using Torpedia.Ui;

namespace BAD;

internal static class Parts
{
    private static readonly HashSet<string> Failed = [];

    /// <summary>A part that fails is switched off until the next start, and says so once.</summary>
    internal static void Safely(string part, Action action)
    {
        if (Fleet.IsEmpty || Failed.Contains(part))
        {
            return;
        }
        try
        {
            action();
        }
        catch (Exception exception)
        {
            Failed.Add(part);
            BadMod.Log($"{part}: switched off until the next start: {exception}");
        }
    }
}

/// <summary>The game clears the fog around the crew: the drone is added to that list, so that its hunt can be seen.</summary>
[HarmonyPatch(typeof(VisibilitySystem), "CacheInputs")]
internal static class DroneSees
{
    private static readonly AccessTools.FieldRef<int> Count = AccessTools.StaticFieldRefAccess<int>(AccessTools.Field(typeof(VisibilitySystem), "_cachedCrewCount"));
    private static readonly AccessTools.FieldRef<int[]> Xs = AccessTools.StaticFieldRefAccess<int[]>(AccessTools.Field(typeof(VisibilitySystem), "_cachedCrewWorldX"));
    private static readonly AccessTools.FieldRef<int[]> Ys = AccessTools.StaticFieldRefAccess<int[]>(AccessTools.Field(typeof(VisibilitySystem), "_cachedCrewWorldY"));

    private static void Postfix() => Parts.Safely("fog", () =>
    {
        foreach (BadBay bay in Fleet.Aboard)
        {
            if (bay.IsOut && Count() < Xs().Length)
            {
                // The same rounding the game uses.
                Xs()[Count()] = (int)MathF.Floor(bay.Position.X + 0.25f);
                Ys()[Count()] = (int)MathF.Floor(bay.Position.Y + 0.25f);
                Count()++;
            }
        }
    });
}

/// <summary>A little light on the drone while it is out.</summary>
[HarmonyPatch(typeof(FlareLightStager), nameof(FlareLightStager.StageInto))]
internal static class DroneShines
{
    private static void Postfix(Light2DSystem lightSystem, int frame, floatRect cameraBounds, int tileCountX, int tileCountY, ref int __result)
    {
        if (!RenderOptions.Lighting)
        {
            return;
        }
        int added = 0;
        Parts.Safely("light", () =>
        {
            foreach (BadBay bay in Fleet.Aboard)
            {
                if (!bay.IsOut || BadMod.LightPercent?.Value == 0)
                {
                    continue;
                }
                // White and close, so that the drone can be seen as it is. The red of its eyes and mouth is in its picture.
                Light2DInstance plain = LightStaging.BuildInstance(bay.Position, 4f, 0.4f * BadMod.Share(BadMod.LightPercent), 0xFFFFFFFF, 0.9f, 0f, 0f, 360f, cameraBounds, tileCountX, tileCountY);
                added += lightSystem.TryAppendVisible(frame, in plain) ? 1 : 0;
            }
        });
        __result += added;
    }
}

/// <summary>
/// The game draws from back to front: chains of winches, then the vessel with its devices. Out in the water the drone is
/// drawn with the chains; in its bay, or near it, right after the devices.
/// </summary>
[HarmonyPatch(typeof(Winch), nameof(Winch.SubmitAllChainSegments))]
internal static class DronePicture
{
    /// <summary>Metres a pixel: the same as C.E.D., so that the one inside is as big as the real one.</summary>
    private const float PIXEL = 1.05f / 384f, CAGE = 1f / 256f;

    private const int JAWS = 6;

    // From the middle of the body's picture, looking right.
    private static readonly float2 TailAt = new(-316f * PIXEL, 0f), LampAt = new(10f * PIXEL, 50f * PIXEL), JawsAt = new(200f * PIXEL, 0f), EyesAt = new(106f * PIXEL, 0f);

    private static ushort _body, _left, _tail, _lamp, _eyes, _glow, _silt, _front, _door, _warning;
    private static readonly ushort[] Jaws = new ushort[JAWS];

    /// <summary>From back to front: tail, body, light, jaws, eyes.</summary>
    private static readonly SpriteVisual[] Drone = [Blank(7), Blank(8), Blank(9), Blank(10), Blank(11)];
    private static readonly SpriteVisual[] Halo = [Blank(6)];

    /// <summary>Behind the drone the open floor, in front of it the bars and the lamp.</summary>
    private static readonly SpriteVisual[] Floor = [Blank(4), Blank(5)], Bars = [Blank(12), Blank(13)];

    /// <summary>How wide the halo is, in metres.</summary>
    private const float HALO = 3.6f;

    internal static SpriteVisual Blank(int order)
    {
        SpriteVisual sprite = new() { Color = float4.One, CachedTransform = new Transform(), Enabled = true, RotateWithTransform = true };
        sprite.SetSorting(LayerGroup.Water, order);
        return sprite;
    }

    private static bool Ready(BadBayDef def)
    {
        if (_body != 0)
        {
            return true;
        }
        foreach (DataRef<TextureDef>? texture in new[] { def.BodyTexture, def.BodyLeftTexture, def.JawsTexture, def.TailTexture, def.LampTexture, def.EyesTexture, def.GlowTexture, def.SiltTexture, def.FrontTexture, def.DoorTexture, def.WarningTexture })
        {
            if (texture?.Def is not { IsResident: true })
            {
                return false;
            }
        }
        float4 whole = TextureAtlas.IdentityRect;
        _left = Frame("BadLeft", def.BodyLeftTexture!, 900f, 620f, whole);
        _tail = Frame("BadTail", def.TailTexture!, 300f, 320f, whole);
        _lamp = Frame("BadLamp", def.LampTexture!, 260f, 260f, whole);
        _eyes = Frame("BadEyes", def.EyesTexture!, 140f, 320f, whole);
        // One metre wide: the scale is their size.
        _glow = Frame("BadGlow", def.GlowTexture!, 1f / PIXEL, 1f / PIXEL, whole);
        _silt = Frame("BadSilt", def.SiltTexture!, 1f / PIXEL, 1f / PIXEL, whole);
        _front = Frame("BadCageFront", def.FrontTexture!, 768f * CAGE / PIXEL, 512f * CAGE / PIXEL, whole);
        _door = Frame("BadCageDoor", def.DoorTexture!, 768f * CAGE / PIXEL, 64f * CAGE / PIXEL, whole);
        _warning = Frame("BadCageLamp", def.WarningTexture!, 128f * CAGE / PIXEL, 128f * CAGE / PIXEL, whole);
        for (int i = 0; i < JAWS; i++)
        {
            Jaws[i] = Frame($"BadJaws{i}", def.JawsTexture!, 480f, 500f, new float4((float)i / JAWS, 0f, 1f / JAWS, 1f));
        }
        _body = Frame("BadBody", def.BodyTexture!, 900f, 620f, whole);
        return true;
    }

    private static ushort Frame(string name, DataRef<TextureDef> texture, float wide, float high, float4 part)
    {
        TextureDef def = texture.Def!;
        return SpriteFrameTable.Register(name, def.TextureId, new float2(wide, high) * PIXEL, uvRect: TextureAtlas.Compose(in def.PageRect, in part), uvClip: def.PageClip);
    }

    private static void Postfix()
    {
        Parts.Safely("sand", () =>
        {
            if (_silt != 0)
            {
                Silt.Draw(_silt);
            }
        });
        Draw(false);
    }

    private static bool IsInFront(BadBay bay) => bay.State == DroneState.Docked || Water.Distance(bay.Position, bay.Berth) < 3f;

    /// <summary>The halo, behind the drone: it shines by itself, whatever the light around it.</summary>
    private static void Shine(BadBay bay, float2 at, in Tilt tilt)
    {
        float4 lamp = bay.Lamp;
        ref SpriteVisual halo = ref Halo[0];
        halo.Enabled = lamp.W > 0f;
        halo.FrameId = _glow;
        halo.ForceUnlit = true;
        halo.Color = new float4(lamp.X, lamp.Y, lamp.Z, MathF.Min(1f, 0.32f * lamp.W * BadMod.Share(BadMod.LightPercent)));
        halo.CachedTransform.LocalPosition = at;
        halo.CachedTransform.LocalScale = new float2(HALO, HALO);
        SpriteSubmitter.SubmitSprites(Halo, OutlineTint.None, 0, false, in tilt);
    }

    private static float2 InCage(BadBay bay, float x, float y) =>
        bay.TransformPoint(new float2((x - 384f) * CAGE + bay.Shake, -0.5f - (y - 256f) * CAGE));

    /// <summary>The two halves of the floor, hanging from the corners.</summary>
    private static void DrawFloor(BadBay bay)
    {
        if (bay.Gate <= 0f)
        {
            return;
        }
        for (int i = 0; i < 2; i++)
        {
            ref SpriteVisual half = ref Floor[i];
            half.FrameId = _door;
            half.FlipX = i == 0;
            half.CachedTransform.LocalPosition = InCage(bay, i == 0 ? 18f : 750f, 466f);
            half.CachedTransform.LocalRotation = i == 0 ? -bay.Hang : bay.Hang;
        }
        SpriteSubmitter.SubmitSprites(Floor, OutlineTint.None, 0, false, VesselTilt.For(bay.Transform));
    }

    private static void DrawBars(BadBay bay)
    {
        Bars[0].FrameId = _front;
        Bars[0].CachedTransform.LocalPosition = InCage(bay, 384f, 256f);
        Bars[1].Enabled = bay.IsWarning;
        Bars[1].ForceUnlit = true;
        Bars[1].FrameId = _warning;
        Bars[1].CachedTransform.LocalPosition = InCage(bay, 384f, 58f);
        SpriteSubmitter.SubmitSprites(Bars, OutlineTint.None, 0, false, VesselTilt.For(bay.Transform));
    }

    internal static void Draw(bool inFront) => Parts.Safely("picture", () =>
    {
        foreach (BadBay bay in Fleet.Aboard)
        {
            if (!Ready(bay.BadDef))
            {
                continue;
            }
            if (inFront)
            {
                DrawFloor(bay);
            }
            if (bay.Drone is not null && IsInFront(bay) == inFront)
            {
                DrawDrone(bay);
            }
            if (inFront)
            {
                DrawBars(bay);
            }
        }
    });

    private static void DrawDrone(BadBay bay)
    {
        {
            bool docked = bay.State == DroneState.Docked, left = bay.Roll < 0f && !docked;
            // The vessel can lean, and a docked drone with it.
            Tilt tilt = docked ? VesselTilt.For(bay.Transform) : Tilt.Identity;
            float2 middle = docked ? bay.Berth + new float2(bay.Shake * 1.6f, 0f) : bay.Position;
            float turn = docked ? 0f : left ? bay.Angle - MathF.PI : bay.Angle;
            // On its side, half way through a roll, it is thin.
            float thick = docked ? 1f : MathF.Max(0.3f, MathF.Sin(MathF.Abs(bay.Roll) * MathF.PI * 0.5f));
            float shade = bay.State == DroneState.Dead ? 0.55f : 1f;
            float4 plain = GameTime.UnscaledElapsedTime < bay.FlashUntil ? new(1f, 0.35f, 0.3f, 1f) : new(shade, shade, shade, 1f);
            // Seen from the side a tail that beats gets shorter and longer.
            float beat = docked || bay.State == DroneState.Dead ? 1f : 0.62f + 0.38f * MathF.Cos(bay.Tail * MathF.Tau);
            int jaw = Math.Clamp((int)MathF.Round(bay.Jaws * (JAWS - 1)), 0, JAWS - 1);

            Shine(bay, middle + (docked ? new float2(1f, 0f) : bay.Ahead) * 0.4f, in tilt);
            Put(ref Drone[0], _tail, plain, TailAt, beat);
            Put(ref Drone[1], left ? _left : _body, plain, float2.Zero, 1f);
            // The picture that looks left is a picture of its own.
            Drone[1].FlipX = false;
            Put(ref Drone[2], _lamp, bay.Lamp, LampAt, 1f);
            Drone[2].ForceUnlit = Drone[4].ForceUnlit = true;
            Put(ref Drone[3], Jaws[jaw], plain, JawsAt, 1f);
            Put(ref Drone[4], _eyes, bay.Lamp, EyesAt, 1f);
            SpriteSubmitter.SubmitSprites(Drone, OutlineTint.None, 0, false, in tilt);

            void Put(ref SpriteVisual sprite, ushort frame, float4 colour, float2 offset, float wide)
            {
                sprite.Enabled = frame != 0 && colour.W > 0.01f;
                sprite.FrameId = frame;
                sprite.FlipX = left;
                sprite.Color = colour;
                (float sin, float cos) = MathF.SinCos(turn);
                float x = left ? -offset.X : offset.X, y = offset.Y * thick;
                sprite.CachedTransform.LocalPosition = middle + new float2(x * cos - y * sin, x * sin + y * cos);
                sprite.CachedTransform.LocalScale = new float2(wide, thick);
                sprite.CachedTransform.LocalRotation = turn;
            }
        }
    }
}

/// <summary>The lamps of the vessel's devices are drawn right after the devices, the bay among them.</summary>
[HarmonyPatch(typeof(PowerLampGlow), nameof(PowerLampGlow.Submit))]
internal static class DronePictureInBay
{
    private const byte PLAYER_VESSEL = 2;

    private static void Postfix(byte band)
    {
        if (band == PLAYER_VESSEL)
        {
            DronePicture.Draw(true);
        }
    }
}

/// <summary>A line over the drone: battery, prey, whom it has just bitten. And the edge of its hunt, for a while after it is let loose.</summary>
[HarmonyPatch(typeof(CrewPanelUi), nameof(CrewPanelUi.Draw))]
internal static class DroneText
{
    private static void Postfix() => Parts.Safely("text", () =>
    {
        if (ImGuiManager.Mode != ImguiMode.Game || WorldMapScreen.ShowWorldMap)
        {
            return;
        }
        double now = GameTime.UnscaledElapsedTime;
        foreach (BadBay bay in Fleet.Aboard)
        {
            if (now < bay.RingUntil)
            {
                Reach(bay, (float)Math.Min(1.0, (bay.RingUntil - now) / 0.4));
            }
            string notice = now < bay.NoticeUntil ? bay.Notice : "";
            string status = bay.State switch
            {
                DroneState.Dead => "B.A.D. battery empty",
                _ when bay.IsOut => $"B.A.D.  {bay.Charge * 100f:0}%",
                _ => ""
            };
            string help = notice.Length > 0 ? notice
                : bay.State == DroneState.Dead ? "Bring a sailor or the cage here"
                : bay.IsOut || bay.IsHiding ? bay.ShortState : "";
            if (status.Length == 0 && help.Length == 0)
            {
                continue;
            }
            float2 at = WorldDraw.WorldToScreen((bay.State == DroneState.Docked ? bay.Berth - new float2(0f, 1.6f) : bay.Position + new float2(0f, 1f)));
            if (WorldDraw.IsOnScreen(at))
            {
                Lines(at, status, bay.State == DroneState.Dead || bay.Charge <= 0.2f ? TextColourId.Bad : TextColourId.Body, help, notice.Length > 0);
            }
        }
    });

    // To the side first: above there is the surface, below the ground.
    private static readonly float[] Sides = [0f, 180f, -35f, -145f, -60f, -120f, -90f];

    /// <summary>
    /// Two thin circles, each with its metres: where the drone wakes up, and dashed where it lets go. Only in the water, for
    /// it does not fly, and open where the number stands. What they mean is in the box at the mouse.
    /// </summary>
    private static void Reach(BadBay bay, float strength)
    {
        ImDrawListPtr draw = ImGui.GetBackgroundDrawList();
        float line = TextStyles.Size(TextStyle.Label) * 1.3f;
        Circle(BadBay.Wake, new float3(235f, 95f, 80f), 150f, 2.2f, false, TextColourId.Bad);
        Circle(BadBay.Chase, new float3(240f, 175f, 95f), 110f, 1.8f, true, TextColourId.Warning);

        void Circle(float far, float3 colour, float alpha, float thick, bool dashed, TextColourId words)
        {
            float2 gap = new(float.MaxValue, float.MaxValue);
            foreach (float side in Sides)
            {
                float2 at = WorldDraw.WorldToScreen(On(bay.Berth, far, side));
                if (Depth(On(bay.Berth, far, side)) > 0.5f && WorldDraw.IsOnScreen(at - new float2(line * 2f, line)) && WorldDraw.IsOnScreen(at + new float2(line * 2f, line)))
                {
                    gap = at;
                    break;
                }
            }
            // Pieces of half a metre or so; a dash is two of them, and two are left out.
            int pieces = Math.Max(24, (int)(MathF.Tau * far / 0.6f / 4f) * 4);
            for (int i = 0; i < pieces; i++)
            {
                if (dashed && i % 4 >= 2)
                {
                    continue;
                }
                float2 from = On(bay.Berth, far, i * 360f / pieces), to = On(bay.Berth, far, (i + 1) * 360f / pieces);
                float deep = MathF.Min(Depth(from), Depth(to));
                if (deep <= 0f)
                {
                    continue;
                }
                float2 a = WorldDraw.WorldToScreen(from), b = WorldDraw.WorldToScreen(to), middle = (a + b) * 0.5f - gap;
                if (MathF.Abs(middle.X) < line * 1.7f && MathF.Abs(middle.Y) < line * 0.8f)
                {
                    continue;
                }
                byte shown = (byte)(alpha * strength * MathF.Min(1f, deep / 2.5f));
                draw.AddLine(a, b, new ImColor8((byte)colour.X, (byte)colour.Y, (byte)colour.Z, shown), thick);
            }
            if (gap.X < float.MaxValue && strength > 0.5f)
            {
                TextStyles.PaintCentred(draw, TextStyle.OverPicture, new float2(gap.X, gap.Y - line * 0.5f), in ColourSets.Outlined(words), $"{far:0} m");
            }
        }
    }

    private static float Depth(float2 at) => Torpedia.Ocean.OceanCurrent.SurfaceYAt(at.X) - at.Y;

    private static float2 On(float2 centre, float far, float degrees)
    {
        (float sin, float cos) = MathF.SinCos(degrees * MathF.PI / 180f);
        return centre + new float2(cos, sin) * far;
    }

    private static void Lines(float2 at, string status, TextColourId colour, string help, bool loud)
    {
        ImDrawListPtr draw = ImGui.GetBackgroundDrawList();
        float line = TextStyles.Size(TextStyle.Label) * 1.3f;
        float2 top = new(at.X, at.Y - ((status.Length > 0 ? 1f : 0f) + (help.Length > 0 ? 1f : 0f)) * line);
        if (status.Length > 0)
        {
            TextStyles.PaintCentred(draw, TextStyle.OverPicture, top, in ColourSets.Outlined(colour), status);
            top.Y += line;
        }
        if (help.Length > 0)
        {
            TextStyles.PaintCentred(draw, TextStyle.OverPicture, top, in ColourSets.Outlined(loud ? TextColourId.Warning : TextColourId.Dim), help);
        }
    }
}
