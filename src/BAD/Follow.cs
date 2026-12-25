using Brutal.Numerics;
using HarmonyLib;
using Torpedia;
using Torpedia.InputSystem;
using Torpedia.Rendering;
using Torpedia.Ui;

namespace BAD;

/// <summary>
/// A click on the drone, and the camera goes with it. The game only follows sailors, so this is a follower of its own. Esc
/// lets it go, and so does moving the camera, following a sailor, or the drone back in its bay.
/// </summary>
internal static class Follow
{
    private const float GRAB = 1.4f, GRAB_PIXELS = 18f, LEAD = 4f;

    private delegate void Clamp(CameraController controller, ref float3 position);

    private static readonly Clamp? Clamped = AccessTools.Method(typeof(CameraController), "ClampCameraPosition")?.CreateDelegate<Clamp>();
    private static readonly AccessTools.FieldRef<float> HalfHeight = AccessTools.StaticFieldRefAccess<float>(AccessTools.Field(typeof(CameraController), "_currentOrtho"));
    private static readonly AccessTools.FieldRef<CameraController, float3> Moved = AccessTools.FieldRefAccess<CameraController, float3>("_frameVelocity");
    private static readonly AccessTools.FieldRef<CameraController, bool> Dragged = AccessTools.FieldRefAccess<CameraController, bool>("_isMouseAnchored");
    private static readonly System.Reflection.FieldInfo? GameLock = AccessTools.Field(typeof(CameraController), "_lock");

    /// <summary>A question of the game on the screen: Esc answers that one.</summary>
    private static readonly Func<Popup>? Asked = AccessTools.Method(typeof(Popup), "ActiveHead")?.CreateDelegate<Func<Popup>>();

    private static BadBay? _bay;
    private static bool _wasOut;
    private static float2 _lead;

    internal static bool IsOn => _bay is not null;

    private static float2 PlaceOf(BadBay bay) => bay.IsOut || bay.State == DroneState.Dead ? bay.Position : bay.Berth;

    // ---- to start and to stop

    /// <summary>A sailor or a thing under the mouse goes first, unless it is the bay.</summary>
    internal static void Click()
    {
        if (!Controls.MousePrimary.WasPressedThisFrame || !Cursor.AllowMouseInput || PauseMenu.ShowPauseMenu || GameManager.UiDisabled
            || ImGuiManager.Mode != ImguiMode.Game || ShipEditor.Instance is not { EditorMode: EditorMode.None })
        {
            return;
        }
        Thing? under = CursorManager.Instance.CursorTarget;
        if (under is Human)
        {
            return;
        }
        float2 mouse = CameraController.ScreenToWorld(InputController.MousePosition);
        BadBay? best = null;
        float nearest = float.MaxValue;
        foreach (BadBay bay in Fleet.Aboard)
        {
            if (bay.Drone is null)
            {
                continue;
            }
            float2 at = PlaceOf(bay);
            float metre = Water.Distance(WorldDraw.WorldToScreen(at), WorldDraw.WorldToScreen(at + new float2(1f, 0f)));
            float far = bay.State == DroneState.Docked && ReferenceEquals(under, bay) ? 0f : Water.Distance(mouse, at);
            if (far < MathF.Max(GRAB, GRAB_PIXELS / MathF.Max(metre, 1f)) && far < nearest)
            {
                nearest = far;
                best = bay;
            }
        }
        if (best is not null && !ReferenceEquals(best, _bay))
        {
            // A lock of the game would pull the other way.
            CameraController.ReleaseLock();
            _bay = best;
            _wasOut = best.IsOut;
            _lead = float2.Zero;
            best.Say("Following B.A.D. Esc to stop");
            BadMod.Log("the camera follows the drone.");
        }
    }

    internal static void Stop(string why)
    {
        if (_bay is not null)
        {
            _bay = null;
            BadMod.Log($"the camera lets the drone go: {why}.");
        }
    }

    /// <summary>The first Esc is for the camera. The next one is the game's again.</summary>
    internal static void Escape()
    {
        if (_bay is null || !(Controls.CloseWindow.WasPressedThisFrame || Controls.PauseMenu.WasPressedThisFrame)
            || PauseMenu.ShowPauseMenu || WorldMapScreen.ShowWorldMap || Asked?.Invoke() is not null)
        {
            return;
        }
        Stop("Esc");
        Controls.CloseWindow.WasPressedThisFrame = false;
        Controls.PauseMenu.WasPressedThisFrame = false;
        Controls.Cancel.WasPressedThisFrame = false;
    }

    // ---- each frame

    internal static void Move(Camera2D? camera, float dt)
    {
        if (_bay is not { } bay || camera is null)
        {
            return;
        }
        if (bay.IsDestroying || bay.Drone is null || !Fleet.Aboard.Contains(bay))
        {
            Stop("there is no drone any more");
            return;
        }
        if (_wasOut && bay.State == DroneState.Docked)
        {
            Stop("it is back in its cage");
            return;
        }
        _wasOut |= bay.IsOut;
        if (GameLock is not null && Convert.ToInt32(GameLock.GetValue(null)) != 0)
        {
            Stop("the camera follows something else");
            return;
        }

        // It looks a little toward the prey: the drone goes round and round, the camera should not.
        float half = MathF.Max(1f, HalfHeight());
        float2 at = PlaceOf(bay), lead = float2.Zero;
        if (bay.State == DroneState.Hunting && bay.Target is { } prey)
        {
            lead = Shorten((Prey.PlaceOf(prey) - at) * 0.4f, MathF.Min(LEAD, half * 0.35f));
        }
        dt = MathF.Min(dt, 0.1f);
        _lead += (lead - _lead) * (1f - MathF.Exp(-2.5f * dt));
        float3 place = camera.Position;
        float2 goal = at + _lead, now = place.XY;
        now += (goal - now) * (1f - MathF.Exp(-4f * dt));
        // Never out of the picture, however fast it is; but the first flight to it is a flight, not a jump.
        float2 behind = now - goal;
        float most = half * 0.5f;
        if (behind.Length() > most)
        {
            now = goal + Shorten(behind, MathF.Max(most, behind.Length() - 40f * dt));
        }
        float3 to = new(now.X, now.Y, place.Z);
        if (CameraController.Instance is { } controller)
        {
            Clamped?.Invoke(controller, ref to);
        }
        camera.Position = to;
    }

    /// <summary>The player moves the camera: it is theirs.</summary>
    internal static void Yield(CameraController controller)
    {
        if (_bay is not null && (Dragged(controller) || Moved(controller).XY.LengthSquared() > 0f))
        {
            Stop("moved by hand");
        }
    }

    private static float2 Shorten(float2 way, float most)
    {
        float far = way.Length();
        return far > most ? way * (most / far) : way;
    }
}

[HarmonyPatch(typeof(CameraController), nameof(CameraController.FollowLock))]
internal static class CameraGoesAlong
{
    private static void Postfix(Camera2D camera, float deltaTime) => Parts.Safely("camera", () => Follow.Move(camera, deltaTime));
}

[HarmonyPatch(typeof(CameraController), nameof(CameraController.Update))]
internal static class CameraYields
{
    private static void Postfix(CameraController __instance) => Parts.Safely("camera", () => Follow.Yield(__instance));
}

[HarmonyPatch(typeof(CursorManager), nameof(CursorManager.Update))]
internal static class ClickOnDrone
{
    private static void Postfix() => Parts.Safely("camera", Follow.Click);
}

[HarmonyPatch(typeof(GameManager), nameof(GameManager.HandleHotKeys))]
internal static class EscapeFromDrone
{
    private static void Prefix() => Parts.Safely("camera", Follow.Escape);
}
