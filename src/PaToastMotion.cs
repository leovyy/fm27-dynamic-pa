using System;

internal static class PaToastMotion
{
    internal static bool UsesMotion(bool preview, bool notificationsAnimated) => preview || notificationsAnimated;
    internal static float Breath(float seconds) => .5f + .5f * MathF.Sin(seconds * 1.85f);
    internal static float HaloScale(float breath, bool hovered) => 1f + .10f * breath + (hovered ? .10f : 0f);
    internal static float HaloOpacity(float breath, bool hovered) => Unit(.18f + .20f * breath + (hovered ? .30f : 0f));
    internal const int ExposureSamples = 7;

    internal readonly struct Spin
    {
        internal readonly float Angle, Speed, Width, Height;
        internal float Blur => Unit((MathF.Abs(Speed) - 600f) / 2900f);
        internal float ExposureArc => Math.Clamp(Speed * .026f, -126f, 126f);
        internal Spin(float angle, float speed, float width, float height)
        {
            Angle = angle;
            Speed = speed;
            Width = width;
            Height = height;
        }

        internal float ExposureAngle(int index) => -ExposureArc * (ExposureSamples - index) / ExposureSamples;
        // Composite far samples first. These weights give each moment comparable influence.
        internal float ExposureOpacity(int index) => Blur / (index + 1f + 4f * (1f - Blur));
        internal float FaceOpacity => 1f - .72f * Blur;
    }

    internal readonly struct Frame
    {
        internal readonly float Opacity, X, Y, Scale, Ring;
        internal readonly float BallX, BallY, BallScale, BallTilt;

        internal Frame(float opacity, float x, float y, float scale, float ring,
            float ballX, float ballY, float ballScale, float ballTilt)
        {
            Opacity = opacity;
            X = x;
            Y = y;
            Scale = scale;
            Ring = ring;
            BallX = ballX;
            BallY = ballY;
            BallScale = ballScale;
            BallTilt = ballTilt;
        }
    }

    internal static float RevealDelay(bool story, bool up)
    {
        if (story) return up ? 1.60f : 1.82f;
        return up ? .87f : 1.00f;
    }

    internal static float Duration(bool story, bool up) => story ? (up ? 3.55f : 3.85f) : (up ? 2.25f : 2.45f);

    internal static float CardClearance(float elapsed, bool story, bool up)
    {
        float allowed = 1f - Unit((elapsed / Duration(story, up) - .62f) / .34f);
        return (story ? 63f : 48f) * allowed * allowed;
    }

    internal static Spin SpinAt(float elapsed, bool story, bool up)
    {
        float duration = Duration(story, up);
        if (elapsed <= 0f || elapsed >= duration) return new Spin(0f, 0f, 1f, 1f);

        const float step = 1f / 240f;
        float speed = (Turn(elapsed + step, story, up) - Turn(elapsed - step, story, up)) / (2f * step);
        float angle = Turn(elapsed, story, up) % 360f;
        if (!story)
        {
            float brake = up ? 0f : Pulse(elapsed, 1.11f, 1.48f);
            return new Spin(angle, speed, 1f + .11f * brake, 1f - .24f * brake);
        }
        if (up)
        {
            float firstFlip = Pulse(elapsed, .19f, .68f);
            float secondFlip = Pulse(elapsed, .72f, 1.42f);
            return new Spin(angle, speed, 1f - .49f * firstFlip, 1f - .31f * secondFlip);
        }
        float wobble = Pulse(elapsed, .82f, 1.45f);
        float clamp = Pulse(elapsed, 1.94f, 2.44f);
        return new Spin(angle, speed, 1f - .36f * wobble + .10f * clamp, 1f - .33f * clamp);
    }

    static float Turn(float seconds, bool story, bool up)
    {
        if (!story && up)
            return Revolutions(seconds, 10f, .025f, 1.17f, .12f, .28f) + 10f * Pulse(seconds, 1.17f, 1.46f);
        if (!story)
            return 28f * Pulse(seconds, 0f, .25f) + Revolutions(seconds, -10f, .127f, 1.24f, .15f, .11f)
                + 14f * Pulse(seconds, 1.24f, 1.48f);
        if (up)
            return Revolutions(seconds, 4f, .06f, .64f, .14f, .10f)
                + Revolutions(seconds, 15f, .68f, 2.08f, .14f, .34f) + 13f * Pulse(seconds, 2.08f, 2.50f);

        return Revolutions(seconds, -8f, .04f, .89f, .12f, .12f)
            + Revolutions(seconds, 5f, .89f, 1.42f, .11f, .10f)
            + Revolutions(seconds, -9f, 1.42f, 2.27f, .14f, .12f) + 16f * Pulse(seconds, 2.27f, 2.63f);
    }

    // Integral of a smooth launch, sustained speed and a smooth brake.
    static float Revolutions(float seconds, float turns, float start, float end, float launch, float brake)
    {
        float travel = end - start - (launch + brake) * .5f;
        float time = Math.Clamp(seconds, start, end);
        float elapsed = time <= end - brake
            ? RampedTravel(time - start, launch)
            : travel - RampedTravel(end - time, brake);
        return 360f * turns * (elapsed / travel);
    }

    static float RampedTravel(float time, float ramp)
    {
        if (time >= ramp) return time - ramp * .5f;
        float t = time / ramp;
        return ramp * t * t * t * (1f - .5f * t);
    }

    internal static Frame At(float elapsed, bool story, bool up)
    {
        float entry = Unit((elapsed - RevealDelay(story, up)) / (story ? .88f : .62f));
        float rest = 1f - entry;
        float approach = rest * rest * rest;
        float beat = Unit(elapsed / Duration(story, up));
        float ring = Pulse(beat, .03f, .77f);
        float rebound = Pulse(entry, .32f, .98f);
        if (up && !story)
        {
            float lift = Pulse(beat, .04f, .65f);
            return new Frame(1f - approach, 31f * approach - 4f * rebound, 17f * approach - 2f * rebound,
                1f - .055f * approach, ring, 9f * lift, -23f * lift, .47f * lift, -12f * lift);
        }
        if (!story)
        {
            float lockOn = Pulse(beat, .04f, .48f);
            float drop = Pulse(beat, .25f, .72f);
            return new Frame(1f - approach, 21f * approach, -21f * approach + 3f * rebound,
                1f - .075f * approach, ring, 4f * drop, -3f * lockOn + 19f * drop,
                .36f * lockOn + .24f * drop, 7f * lockOn - 11f * drop);
        }
        if (up)
        {
            float gather = Pulse(beat, .02f, .48f);
            float launch = Pulse(beat, .28f, .75f);
            return new Frame(1f - approach, 43f * approach - 5f * rebound, 22f * approach - 3f * rebound,
                1f - .09f * approach, Math.Max(ring, launch), 13f * launch,
                -8f * gather - 29f * launch, .42f * gather + .52f * launch, 12f * gather - 20f * launch);
        }

        float release = Pulse(beat, .02f, .41f);
        float fall = Pulse(beat, .29f, .80f);
        return new Frame(1f - approach, 27f * approach, -33f * approach + 4f * rebound,
            1f - .11f * approach, Math.Max(ring, fall), 9f * fall, -11f * release + 26f * fall,
            .49f * release + .32f * fall, -13f * release + 16f * fall);
    }

    static float Unit(float value) => Math.Clamp(value, 0f, 1f);

    static float Pulse(float value, float start, float end)
    {
        if (value <= start || value >= end) return 0f;
        float wave = MathF.Sin((value - start) / (end - start) * MathF.PI);
        return wave * wave;
    }
}

