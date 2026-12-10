using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace NeonCity
{
    // A sale on the HUD. The bricks that were sold jump out at the crosshair,
    // small and each in its own colour, and fly over to the credits, turning
    // into credits on the way. Every one that lands puts its share on the
    // number, which swells a little each time.
    public sealed partial class NeonCityHud
    {
        private const int SaleBricks = 16;              // the most that are drawn, however many were sold
        private const float SaleSpread = 0.3f;          // from the first brick out to the last, at most
        private const float SaleGap = 0.045f;           // from one brick to the next, at most
        private const float SalePopTime = 0.22f;        // out of the crosshair
        private const float SaleFan = 70f;              // degrees to either side of straight up
        private const float SaleFlyTime = 0.45f;        // and over to the credits
        private const float SaleLate = 0.25f;           // a sale older than this is not acted out
        private const float SaleSwell = 0.16f;          // of the number's size, as a brick lands
        private const float SaleSwellTime = 0.07f;      // and how fast that settles again

        private BrickBurst saleBurst;
        private float shownSwell = -1f;

        private void BuildSale()
        {
            // Over everything else there is while playing.
            saleBurst = Track(new BrickBurst
            {
                Target = creditsValue, Credit = Yellow,
                Backing = WithAlpha(PlateColor, DarkAlpha(0.75f))
            });
            Stretch(saleBurst);
            playLayer.Add(saleBurst);

            // The number swells from its right-hand end, where it is anchored.
            creditsValue.usageHints = UsageHints.DynamicTransform;
            creditsValue.style.transformOrigin =
                new TransformOrigin(Length.Percent(100f), Length.Percent(50f));
        }

        /// <summary>
        /// Sends off the bricks of the sale just made. False when there is
        /// nothing to show, and the credits then count up in their own time.
        /// </summary>
        private bool BeginSale(float sale, float now)
        {
            int sold = game.LastSaleCount;
            if (sold <= 0 || now - sale > SaleLate) return false;

            int count = Mathf.Min(sold, SaleBricks);
            float gap = count > 1 ? Mathf.Min(SaleGap, SaleSpread / (count - 1)) : 0f;
            saleBurst.Begin(sale, count, gap);

            Vector4[] palette = world.Palette;
            IReadOnlyList<int> byColor = game.LastSaleByColor;
            float first = NextRandom();
            for (int i = 0; i < count; i++)
            {
                // Bricks picked evenly through the bag, so the colours come
                // out in the shares they were sold in.
                int brick = Mathf.Min(sold - 1, Mathf.FloorToInt((i + NextRandom()) * sold / count));
                int color = 0;
                while (color < byColor.Count - 1 && brick >= byColor[color])
                {
                    brick -= byColor[color];
                    color++;
                }
                // The palette is linear; the panel wants display colours.
                Color hue = palette != null && color < palette.Length
                    ? new Color(palette[color].x, palette[color].y, palette[color].z, 1f).gamma
                    : Ink;

                // Up out of the crosshair in a fan, clear of the prompt beside
                // it, and no two of them the same way.
                float across = Mathf.Repeat(first + i * 0.618034f, 1f);
                float angle = (Mathf.Lerp(-SaleFan, SaleFan, across) - 90f) * Mathf.Deg2Rad;
                float reach = Mathf.Lerp(34f, 84f, NextRandom());
                float spin = Mathf.Lerp(200f, 440f, NextRandom()) * (NextRandom() < 0.5f ? -1f : 1f);
                saleBurst.Set(i, hue, new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * reach,
                              NextRandom() * 360f, spin, Mathf.Lerp(50f, 150f, NextRandom()));
            }

            // Shuffled, or they would leave colour by colour.
            for (int i = count - 1; i > 0; i--)
                saleBurst.SwapHues(i, Mathf.Min(i, Mathf.FloorToInt(NextRandom() * (i + 1))));
            return true;
        }

        /// <summary>Moves the bricks on, and lets the credits answer each one that lands.</summary>
        private void RefreshSale(float now)
        {
            saleBurst.Tick(now);

            float swell = Mathf.Exp(-saleBurst.SinceLanding(now) / SaleSwellTime);
            if (swell < 0.004f) swell = 0f;
            if (Mathf.Approximately(swell, shownSwell)) return;
            shownSwell = swell;
            float scale = 1f + SaleSwell * swell;
            creditsValue.style.scale = new Scale(new Vector3(scale, scale, 1f));
            creditsValue.style.color = Color.Lerp(Yellow, Color.white, 0.8f * swell);
        }

        /// <summary>The bricks of a sale, on their way from the crosshair to the credits.</summary>
        private sealed class BrickBurst : VisualElement
        {
            private const float Width = 22f;        // of a brick, which is half as high
            private const float LineWidth = 2f;

            public VisualElement Target;            // where they land
            public Color Credit;                    // what they turn into
            public Color Backing;                   // the dark face of a brick

            private readonly Color[] hues = new Color[SaleBricks];
            private readonly Vector2[] pops = new Vector2[SaleBricks];
            private readonly float[] turns = new float[SaleBricks];
            private readonly float[] spins = new float[SaleBricks];
            private readonly float[] bows = new float[SaleBricks];
            private int count;
            private float start = -1000f;
            private float gap;
            private float time;
            private bool drawing;

            public BrickBurst()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
            }

            /// <summary>When the first brick lands.</summary>
            public float FirstLanding => start + SalePopTime + SaleFlyTime;

            /// <summary>When the last one does.</summary>
            public float LastLanding => FirstLanding + gap * Mathf.Max(0, count - 1);

            public void Begin(float sale, int bricks, float between)
            {
                start = sale;
                count = Mathf.Clamp(bricks, 0, SaleBricks);
                gap = between;
            }

            /// <param name="pop">Where the brick hangs before it leaves, from the crosshair.</param>
            /// <param name="turn">Degrees it is turned by when it comes out.</param>
            /// <param name="spin">Degrees a second it goes on turning.</param>
            /// <param name="bow">How far its way to the credits bows upward.</param>
            public void Set(int index, Color hue, Vector2 pop, float turn, float spin, float bow)
            {
                hues[index] = hue;
                pops[index] = pop;
                turns[index] = turn;
                spins[index] = spin;
                bows[index] = bow;
            }

            public void SwapHues(int a, int b)
            {
                (hues[a], hues[b]) = (hues[b], hues[a]);
            }

            /// <summary>The share of the bricks that have landed, from 0 to 1.</summary>
            public float Landed(float now)
            {
                float since = now - FirstLanding;
                if (count == 0) return 1f;
                if (since < 0f) return 0f;
                int landed = gap > 0f ? Mathf.FloorToInt(since / gap) + 1 : count;
                return Mathf.Min(landed, count) / (float)count;
            }

            /// <summary>Seconds since a brick last landed. Infinity before the first.</summary>
            public float SinceLanding(float now)
            {
                float since = now - FirstLanding;
                if (count == 0 || since < 0f) return float.PositiveInfinity;
                if (gap <= 0f || since >= gap * (count - 1)) return now - LastLanding;
                return Mathf.Repeat(since, gap);
            }

            public void Tick(float now)
            {
                bool flying = count > 0 && now >= start && now < LastLanding;
                if (!flying && !drawing) return;

                // Once more after the last one has landed, to clear up.
                drawing = flying;
                time = now;
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context)
            {
                if (!drawing || Target == null) return;

                float pixels = Shapes.PixelsPerUnit(this);
                float line = Shapes.Snap(LineWidth, pixels);
                Vector2 from = new Vector2(layout.width, layout.height) * 0.5f;
                Vector2 to = this.WorldToLocal(Target.worldBound.center);
                Vector2[] points = Shapes.Points;

                for (int i = 0; i < count; i++)
                {
                    float age = time - start - gap * i;
                    if (age < 0f || age >= SalePopTime + SaleFlyTime) continue;

                    Vector2 hang = from + pops[i];
                    Vector2 at;
                    float size;
                    float fade = 1f;
                    Color color = hues[i];
                    if (age < SalePopTime)
                    {
                        // Out of the crosshair, fast, and a little too big at first.
                        float back = age / SalePopTime - 1f;
                        at = Vector2.Lerp(from, hang, 1f + back * back * back);
                        size = 1f + 2.70158f * back * back * back + 1.70158f * back * back;
                    }
                    else
                    {
                        // Over to the credits: slowly at first, on a way that
                        // bows upward, and a credit by the time it is there.
                        float along = (age - SalePopTime) / SaleFlyTime;
                        float u = along * along * along;
                        Vector2 way = to - hang;
                        Vector2 up = new Vector2(way.y, -way.x).normalized;
                        if (up.y > 0f) up = -up;
                        Vector2 over = hang + 0.5f * way + up * bows[i];
                        at = (1f - u) * (1f - u) * hang + 2f * u * (1f - u) * over + u * u * to;
                        size = Mathf.Lerp(1f, 0.7f, u);
                        color = Color.Lerp(color, Credit, Mathf.SmoothStep(
                            0f, 1f, Mathf.InverseLerp(0.2f, 0.75f, u)));
                        fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.9f, 1f, u));
                    }
                    if (size < 0.1f) continue;

                    float angle = (turns[i] + spins[i] * age) * Mathf.Deg2Rad;
                    Vector2 right = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (0.5f * Width * size);
                    Vector2 down = new Vector2(-right.y, right.x) * 0.5f;
                    points[0] = at - right - down;
                    points[1] = at + right - down;
                    points[2] = at + right + down;
                    points[3] = at - right + down;

                    // Like a brick in the wall: a dark face with lit edges.
                    Shapes.Fill(context, 4, WithAlpha(Backing, Backing.a * fade), pixels);
                    Shapes.Fill(context, 4, WithAlpha(color, LightAlpha(0.45f) * fade), pixels);
                    Shapes.Stroke(context, 4, line, WithAlpha(color, fade), pixels);
                }
            }
        }
    }
}
