using Brutal.Numerics;
using Torpedia;
using Torpedia.Rendering;

namespace BAD;

/// <summary>Sand stirred up by the drone when it goes close over the ground. Only a picture: each puff grows, drifts and fades.</summary>
internal static class Silt
{
    private const int MOST = 48;
    private const float LASTS = 1.8f;

    private struct Cloud
    {
        internal float2 At, Drift;
        internal float Age, Size, Turn, Strength;
    }

    private static readonly Cloud[] Clouds = new Cloud[MOST];
    private static readonly SpriteVisual[] One = [DronePicture.Blank(6)];
    private static int _next;
    private static double _drawn;

    static Silt()
    {
        for (int i = 0; i < MOST; i++)
        {
            Clouds[i].Age = LASTS;
        }
    }

    internal static void Puff(float2 at, float2 drift, float strength)
    {
        Random random = Random.Shared;
        ref Cloud cloud = ref Clouds[_next];
        _next = (_next + 1) % MOST;
        cloud.At = at + new float2(random.NextSingle() - 0.5f, random.NextSingle() * 0.2f) * 0.6f;
        cloud.Drift = drift + new float2(random.NextSingle() - 0.5f, 0.3f + random.NextSingle() * 0.4f);
        cloud.Age = 0f;
        cloud.Size = 0.7f + random.NextSingle() * 0.5f;
        cloud.Turn = random.NextSingle() * MathF.Tau;
        cloud.Strength = Math.Clamp(strength, 0.2f, 1f);
    }

    internal static void Draw(ushort frame)
    {
        double now = GameTime.ElapsedTime;
        float dt = Math.Clamp((float)(now - _drawn), 0f, 0.1f);
        _drawn = now;
        for (int i = 0; i < MOST; i++)
        {
            ref Cloud cloud = ref Clouds[i];
            if (cloud.Age >= LASTS)
            {
                continue;
            }
            cloud.Age += dt;
            cloud.At += cloud.Drift * dt;
            cloud.Drift *= MathF.Exp(-1.8f * dt);
            float gone = Math.Clamp(cloud.Age / LASTS, 0f, 1f), size = cloud.Size * (0.7f + 1.5f * MathF.Sqrt(gone));
            ref SpriteVisual sprite = ref One[0];
            sprite.Enabled = frame != 0;
            sprite.FrameId = frame;
            sprite.Color = new float4(0.76f, 0.69f, 0.55f, 0.6f * cloud.Strength * MathF.Min(1f, cloud.Age * 10f) * (1f - gone) * (1f - gone));
            sprite.CachedTransform.LocalPosition = cloud.At;
            sprite.CachedTransform.LocalScale = new float2(size, size);
            sprite.CachedTransform.LocalRotation = cloud.Turn;
            SpriteSubmitter.SubmitSprites(One, OutlineTint.None, 0, false, in Tilt.Identity);
        }
    }
}
