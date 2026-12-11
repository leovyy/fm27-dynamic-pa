using UnityEngine;
using UnityEngine.UIElements;

internal static class PaToastArtwork
{
    internal const float Gutter = 46f;

    // Coordinates register to the 256 px ball.png at the center of the image.
    const float Rim = .85f;
    const float Radar = .49f;
    static readonly Vector2 Lens = new(.37f, .33f);
    static readonly Vector2 HighLight = new(-.53f, -.52f);
    static readonly Color Gold = new(1f, .74f, .36f);
    static readonly Color WhiteGold = new(1f, .95f, .74f);
    static readonly Color Glass = new(.51f, .79f, 1f);
    static readonly Color Copper = new(.99f, .49f, .27f);
    static readonly Color Ink = new(.036f, .064f, .12f);

    internal static void Draw(MeshGenerationContext context, float center, float radius, float elapsed, bool story,
        bool up, bool cardOnLeft, PaToastMotion.Spin spin)
    {
        float t = elapsed / PaToastMotion.Duration(story, up);
        if (t <= 0f || t >= 1f) return;
        float alpha = Progress(t, 0f, .13f) * (1f - Progress(t, .72f, 1f));
        var face = new Face(context.painter2D, center, radius);
        float detail = alpha * (1f - .82f * spin.Blur);
        if (up && story) Breakthrough(face, t, detail);
        else if (story) Setback(face, t, detail);
        else if (up) Lift(face, t, detail);
        else Focus(face, t, detail);
        SpinTrail(face, spin, up, story);
        Signal(face, t, alpha * (1f - Progress(Mathf.Abs(spin.Speed), 100f, 440f)),
            story, up, cardOnLeft ? -1f : 1f);
    }

    static void SpinTrail(Face face, PaToastMotion.Spin spin, bool up, bool story)
    {
        if (spin.Blur <= 0f) return;
        Color accent = up ? Glass : Copper;
        float sweep = -spin.ExposureArc;
        Sweep(face, .50f, 42f, sweep, accent, spin.Blur * .68f, story ? 2.6f : 1.9f);
        Sweep(face, .74f, -136f, sweep, WhiteGold, spin.Blur * .69f, 2.8f);
        Sweep(face, Rim, -151f, sweep * .89f, Gold, spin.Blur * .52f, 1.2f);
        if (story) Sweep(face, Radar + .15f, 119f, sweep * .67f, accent, spin.Blur * .46f, 1.5f);
    }

    static void Sweep(Face face, float radius, float head, float sweep, Color ink, float alpha, float width)
    {
        for (int segment = 0; segment < 5; segment++)
        {
            float from = head + segment * .2f * sweep;
            float to = from + .202f * sweep;
            float weight = 1f - .18f * segment;
            face.Arc(Vector2.zero, radius, System.Math.Min(from, to), Mathf.Abs(to - from), ink,
                alpha * weight * weight, width * weight);
        }
    }

    static void Lift(Face face, float t, float alpha)
    {
        float rise = Progress(t, .06f, .61f);
        float catchLight = Beat(t, .17f, .64f);
        float angle = 148f + 187f * rise;
        face.RimLight(Rim + .015f, angle - 86f, 86f, Gold, alpha, 2.2f);
        face.Arc(Vector2.zero, Rim - .079f, angle - 44f, 53f, Glass, alpha * .68f, 1.2f);
        face.Segment(Vector2.zero, Polar(Radar, angle - 12f), WhiteGold, alpha * .83f, 1.65f);
        face.Arc(Vector2.zero, Radar, angle - 73f, 63f, Gold, alpha * .74f, 1.25f);
        face.Spark(Polar(Rim, angle), .096f, WhiteGold, alpha, .95f);
        face.Spark(HighLight, .14f, Glass, alpha * catchLight, 1.25f);
        face.Arc(Lens, .16f, -76f, 147f, Gold, alpha * .55f, .85f);
        face.RimLight(Rim + .18f * catchLight, -159f, 76f * catchLight, Glass, alpha * catchLight, 1.15f);
    }

    static void Focus(Face face, float t, float alpha)
    {
        float focus = Progress(t, .04f, .53f);
        float release = Progress(t, .47f, .78f);
        float radius = .39f - .23f * focus + .075f * release;
        float darken = Beat(t, .14f, .81f);
        Vector2 end = Vector2.Lerp(Vector2.zero, Lens, Progress(t, .15f, .51f));
        face.Arc(Vector2.zero, Rim - .06f, -146f, 111f, Ink, alpha * darken * .70f, 4.5f);
        face.RimLight(Rim, 24f + 20f * focus, 122f - 39f * focus, Copper, alpha, 1.9f);
        face.Arc(Lens, radius + .05f, -161f, 118f, Gold, alpha * .50f, 1.1f);
        face.Arc(Lens, radius, -27f, 291f, Copper, alpha, 1.8f);
        face.Arc(Lens, .16f, -79f, 115f, WhiteGold, alpha * focus, 1.35f);
        face.Segment(Vector2.zero, end, Gold, alpha * .72f, 1.55f);
        face.Segment(Lens + new Vector2(.08f, .08f), Lens + new Vector2(.26f, .26f),
            Copper, alpha * focus, 1.35f);
        face.Spark(Lens, .092f, WhiteGold, alpha * focus, .9f);
    }

    static void Breakthrough(Face face, float t, float alpha)
    {
        float scan = Progress(t, .02f, .47f);
        float lift = Progress(t, .37f, .76f);
        float flash = Beat(t, .35f, .80f);
        face.Arc(Vector2.zero, Radar, -140f + 292f * scan, 96f, WhiteGold, alpha * .84f, 1.55f);
        face.Arc(Vector2.zero, Rim + .12f + .05f * lift, 171f - 139f * scan, 142f, Glass, alpha * .87f, 1.7f);
        face.RimLight(Rim, -166f + 186f * scan, 102f, Gold, alpha, 2.15f);
        face.Arc(Lens, .16f, -118f - 100f * scan, 169f, WhiteGold, alpha * .84f, 1.3f);

        Vector2 crown = new(-.20f, -.72f);
        Vector2 faceMarker = new(.28f, -.34f);
        Link(face, Lens, faceMarker, t, .16f, .35f, alpha, Glass);
        Link(face, faceMarker, crown, t, .27f, .50f, alpha, WhiteGold);
        Link(face, crown, HighLight, t, .41f, .61f, alpha, Gold);
        face.Spark(crown, .13f + .13f * flash, WhiteGold, alpha * flash, 1.14f);
        face.Arc(Vector2.zero, Rim + .24f + .16f * lift, -164f + 78f * lift, 100f, Gold, alpha * flash * .8f, 1.35f);
        face.Arc(Vector2.zero, Rim + .21f, 20f + 96f * lift, 94f, Glass, alpha * flash * .75f, 1.2f);
        for (int i = 0; i < 5; i++)
        {
            float shimmer = Beat(t, .39f + i * .026f, .76f + i * .022f);
            face.Pip(Polar(Rim + .15f + .23f * lift, -165f + 35f * i), .033f, WhiteGold, alpha * shimmer);
        }
    }

    static void Setback(Face face, float t, float alpha)
    {
        float shutter = Progress(t, .14f, .56f);
        float slide = Progress(t, .31f, .72f);
        face.Arc(Vector2.zero, Rim - .04f, -174f, 158f, Ink, alpha * .72f, 4.7f);
        face.Arc(Vector2.zero, Radar, 12f + 74f * shutter, 136f - 79f * shutter, Gold, alpha, 1.55f);
        face.Arc(Lens, .16f + .15f * (1f - shutter), 103f, 192f - 74f * shutter, Copper, alpha, 1.5f);
        face.Spark(Lens, .12f - .065f * shutter, Gold, alpha * (1f - .49f * slide), .9f);
        for (int i = 0; i < 3; i++)
        {
            float delay = .15f + .082f * i;
            float breakaway = Progress(t, delay, delay + .30f);
            float settle = Beat(t, delay + .08f, .81f + .04f * i);
            float phase = 22f + i * 51f;
            Vector2 sink = new((i - 1) * .04f * slide, (.05f + .15f * breakaway) * slide);
            face.Arc(sink, Rim + .11f * breakaway, phase, 38f - 17f * breakaway,
                i == 1 ? WhiteGold : Copper, alpha * (.62f + .38f * settle), 2.25f);
            face.Pip(sink + Polar(Rim + .12f * breakaway, phase + 44f), .045f, Gold, alpha * settle);
        }
        float aperture = .36f - .22f * shutter;
        face.Segment(new Vector2(-aperture, -.13f), new Vector2(aperture, -.13f), Glass, alpha * .72f, .9f);
        face.Segment(new Vector2(-aperture, .13f), new Vector2(aperture, .13f), Copper, alpha * .8f, 1.3f);
        face.Arc(new Vector2(0f, .17f * slide), Rim + .18f, 42f, 98f, Copper, alpha * slide * .55f, 1.16f);
    }

    static void Link(Face face, Vector2 from, Vector2 to, float t, float start, float end, float alpha, Color ink)
    {
        float phase = Progress(t, start, end);
        if (phase <= 0f) return;
        Vector2 tip = Vector2.Lerp(from, to, phase);
        face.Segment(from, tip, Ink, alpha * .76f, 3.5f);
        face.Segment(from, tip, ink, alpha, 1.4f);
        face.Pip(to, .058f, WhiteGold, alpha * Progress(phase, .73f, 1f));
    }

    static void Signal(Face face, float t, float alpha, bool story, bool up, float side)
    {
        float link = Progress(t, story ? .47f : .40f, .70f);
        if (link <= 0f) return;
        float y = up ? -.29f : .37f;
        float light = alpha * Beat(t, .36f, .91f);
        Vector2 start = new Vector2(side * .81f, y);
        Vector2 hinge = new Vector2(side * 1.10f, y + (up ? -.18f : .13f));
        Vector2 end = new Vector2(side * (story ? 1.85f : 1.55f), hinge.y);
        face.Segment(start, Vector2.Lerp(start, hinge, Progress(link, 0f, .50f)), Gold, light, 1.55f);
        face.Segment(hinge, Vector2.Lerp(hinge, end, Progress(link, .43f, 1f)), Gold, light, 1.3f);
        face.Pip(Vector2.Lerp(hinge, end, Progress(link, .43f, 1f)), .04f, WhiteGold, light);
    }

    static float Progress(float value, float start, float end)
    {
        float t = Mathf.Clamp01((value - start) / (end - start));
        return t * t * (3f - 2f * t);
    }

    static float Beat(float value, float start, float end) =>
        Progress(value, start, (start + end) * .5f) * (1f - Progress(value, (start + end) * .5f, end));

    static Vector2 Polar(float radius, float angle)
    {
        float radians = angle * Mathf.Deg2Rad;
        return radius * new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
    }

    readonly struct Face
    {
        readonly Painter2D _ink;
        readonly float _center, _radius;

        internal Face(Painter2D ink, float center, float radius)
        {
            _ink = ink;
            _center = center;
            _radius = radius;
        }

        Vector2 Screen(Vector2 p) => new(_center + p.x * _radius, _center + p.y * _radius);

        void Begin(Color ink, float alpha, float width)
        {
            _ink.BeginPath();
            ink.a = alpha;
            _ink.strokeColor = ink;
            _ink.lineWidth = width;
        }

        internal void RimLight(float radius, float start, float sweep, Color ink, float alpha, float width)
        {
            Arc(Vector2.zero, radius, start, sweep, Ink, alpha * .73f, width + 3f);
            Arc(Vector2.zero, radius, start, sweep, ink, alpha * .30f, width + 1.9f);
            Arc(Vector2.zero, radius, start, sweep, ink, alpha, width);
            Arc(Vector2.zero, radius, start + .77f * sweep, .23f * sweep, WhiteGold, alpha, .72f);
        }

        internal void Arc(Vector2 center, float radius, float start, float sweep, Color ink, float alpha, float width)
        {
            if (alpha < .02f || sweep <= .1f) return;
            Begin(ink, alpha, width);
            _ink.MoveTo(Screen(center + Polar(radius, start)));
            int segments = Mathf.Max(4, Mathf.CeilToInt(sweep / 11f));
            for (int i = 1; i <= segments; i++)
                _ink.LineTo(Screen(center + Polar(radius, start + sweep * i / segments)));
            _ink.Stroke();
        }

        internal void Segment(Vector2 from, Vector2 to, Color ink, float alpha, float width)
        {
            if (alpha < .02f || (to - from).sqrMagnitude < .0001f) return;
            Begin(ink, alpha, width);
            _ink.MoveTo(Screen(from));
            _ink.LineTo(Screen(to));
            _ink.Stroke();
        }

        internal void Spark(Vector2 p, float size, Color ink, float alpha, float width)
        {
            Segment(p - new Vector2(size, 0f), p + new Vector2(size, 0f), ink, alpha * .85f, width);
            Segment(p - new Vector2(0f, size * 1.16f), p + new Vector2(0f, size * 1.16f), ink, alpha, width);
            Pip(p, size * .39f, WhiteGold, alpha);
        }

        internal void Pip(Vector2 p, float size, Color ink, float alpha)
        {
            if (alpha < .02f) return;
            ink.a = alpha;
            _ink.BeginPath();
            _ink.fillColor = ink;
            _ink.MoveTo(Screen(p + new Vector2(0f, -size)));
            _ink.LineTo(Screen(p + new Vector2(size, 0f)));
            _ink.LineTo(Screen(p + new Vector2(0f, size)));
            _ink.LineTo(Screen(p + new Vector2(-size, 0f)));
            _ink.ClosePath();
            _ink.Fill(FillRule.NonZero);
        }
    }
}
