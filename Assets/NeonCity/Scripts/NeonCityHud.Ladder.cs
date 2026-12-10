using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace NeonCity
{
    // The ladder on the HUD. At a wall it can stand against, a prompt beside
    // the crosshair says that Q sets it and how high it goes there, and
    // names the sign if one keeps it short. On the ladder a plate under the
    // bag says how high the player stands and how far the ladder goes.
    public sealed partial class NeonCityHud
    {
        private const float LadderPlateHeight = 52f;
        private const float LadderPlateTime = 0.2f;
        private const float LadderPromptRest = 0.8f;    // after a take, before the prompt comes back
        private const float LadderRefusalTime = 2.5f;   // the hint says this long why Q did nothing

        // The lime of a hi-vis vest: what there is to climb with.
        private static readonly Color Lime = new Color32(0xB8, 0xFF, 0x3C, 0xFF);

        // The prompt at a wall.
        private Plate ladderPrompt;
        private Fader ladderPromptFade;
        private float ladderPromptShow;
        private Label ladderPromptLine;
        private int shownLadderReach = -1;
        private bool shownLadderSign;

        // The plate on the ladder.
        private Plate ladderPlate;
        private Fader ladderPlateFade;
        private float ladderPlateShow;
        private Label ladderValue;
        private Label ladderRange;
        private SegmentBar ladderBar;
        private int shownLadderHeight = -1;
        private int shownLadderTop = -1;

        // Heights in tenths of a metre, so that climbing builds no strings.
        private string[] ladderHeights = new string[0];

        private void BuildLadder()
        {
            VisualElement centre = Layer(playLayer);
            ladderPrompt = Track(new Plate
            {
                Under = WithAlpha(PlateColor, DarkAlpha(0.7f)), Chamfer = PlateChamfer,
                Border = PlateEdge, BorderWidth = 1f,
                Corners = Plate.TopRight, Rail = Lime, RailWidth = 2f
            });
            ladderPrompt.style.position = Position.Absolute;
            ladderPrompt.style.left = Length.Percent(50f);
            ladderPrompt.style.top = Length.Percent(50f);
            ladderPrompt.style.marginLeft = 84f;
            ladderPrompt.style.marginTop = -24f;
            ladderPrompt.style.width = 188f;
            ladderPrompt.style.height = 48f;
            centre.Add(ladderPrompt);
            ladderPromptFade = new Fader(ladderPrompt);
            ladderPromptFade.Set(0f);

            Plate key = Track(new Plate
            {
                Fill = WithAlpha(Lime, LightAlpha(0.14f)), Border = Lime, BorderWidth = 1f
            });
            Place(key, 14f, 12f, 24f, 24f);
            ladderPrompt.Add(key);
            Label letter = Text(key, oxSemiBold, 14f, Lime, 0f, "Q");
            Place(letter, 0f, 3f, 24f, float.NaN);
            letter.style.unityTextAlign = TextAnchor.UpperCenter;

            Label title = Text(ladderPrompt, monoMedium, 11f, Ink, 3.3f, "LADDER");
            Place(title, 50f, 9f);
            ladderPromptLine = Text(ladderPrompt, monoRegular, 10f, Muted, 1.1f, "");
            Place(ladderPromptLine, 50f, 27f);

            // Under the bag, and in its style.
            ladderPlate = Track(new Plate
            {
                Under = WithAlpha(PlateColor, DarkAlpha(0.55f)), Chamfer = PlateChamfer,
                Border = PlateEdge, BorderWidth = 1f,
                Corners = Plate.BottomLeft, Rail = Lime, RailWidth = 2f, RailOnRight = true
            });
            ladderPlate.style.position = Position.Absolute;
            ladderPlate.style.right = Margin;
            ladderPlate.style.top = Margin + PlateHeight + BagPlateGap + BagPlateHeight + BagPlateGap;
            ladderPlate.style.width = PlateWidth;
            ladderPlate.style.height = LadderPlateHeight;
            playLayer.Add(ladderPlate);
            ladderPlateFade = new Fader(ladderPlate);
            ladderPlateFade.Set(0f);

            Label label = Text(ladderPlate, monoMedium, 11f, Muted, 3.3f, "LADDER");
            Place(label, 16f, 11f);

            // The height changes all the way up. What it is out of does not,
            // so only the first of the two is ever written while climbing.
            VisualElement reading = Box(ladderPlate);
            reading.style.position = Position.Absolute;
            reading.style.right = 15f;
            reading.style.top = 7f;
            reading.style.flexDirection = FlexDirection.Row;
            ladderValue = Text(reading, oxMedium, 18f, Lime, 0.5f, "0.0");
            ladderRange = Text(reading, oxMedium, 18f, Ink, 0.5f, "/ 0 M");
            ladderRange.style.marginLeft = 6f;

            ladderBar = Track(new SegmentBar
            {
                SegmentWidth = 9f, SegmentHeight = 4f, Gap = 3f,
                Lit = Lime, Unlit = WithAlpha(Ink, LightAlpha(0.16f))
            });
            Place(ladderBar, 16f, 34f, 240f, 6f);
            ladderPlate.Add(ladderBar);
        }

        private void RefreshLadder(float now, float deltaTime, NeonGameMode mode, bool snap)
        {
            // The prompt keeps out of the way while bricks are coming off the wall.
            bool prompt = mode == NeonGameMode.Play && !game.InventoryOpen && !game.ShopOpen &&
                          !game.Hidden && game.CanSetLadder &&
                          now - game.LastTakeTime > LadderPromptRest;
            ladderPromptShow = snap ? (prompt ? 1f : 0f)
                : Mathf.MoveTowards(ladderPromptShow, prompt ? 1f : 0f, deltaTime / PromptOpenTime);
            ladderPromptFade.Set(ladderPromptShow);
            if (prompt)
            {
                // A wall lower than the ladder is as far as it goes there. A
                // sign in its way is named, because nothing else explains it.
                int reach = Mathf.RoundToInt(game.LadderTop * 10f);
                bool sign = game.LadderUnderSign;
                if (reach != shownLadderReach || sign != shownLadderSign)
                {
                    shownLadderReach = reach;
                    shownLadderSign = sign;
                    ladderPromptLine.text = sign
                        ? Metres(reach) + " M UP TO A SIGN"
                        : "GOES UP " + Metres(reach) + " M HERE";
                }
            }

            bool climbing = game.OnLadder;
            ladderPlateShow = snap ? (climbing ? 1f : 0f)
                : Mathf.MoveTowards(ladderPlateShow, climbing ? 1f : 0f, deltaTime / LadderPlateTime);
            ladderPlateFade.Set(ladderPlateShow);
            ladderBar.Tick(now);
            if (!climbing) return;

            int top = Mathf.Max(1, Mathf.RoundToInt(game.LadderTop * 10f));
            if (top != shownLadderTop)
            {
                shownLadderTop = top;
                ladderRange.text = "/ " + Metres(top) + " M";
                shownLadderHeight = -1;
            }

            int height = Mathf.Clamp(Mathf.RoundToInt(game.LadderHeight * 10f), 0, top);
            if (height != shownLadderHeight)
            {
                shownLadderHeight = height;
                ladderValue.text = LadderHeightText(height);
                // Every segment is lit only at the very top.
                int segments = height >= top ? 20 : Mathf.Min(19, Mathf.CeilToInt(20f * height / top));
                ladderBar.SetCount(segments, now, !snap);
            }
        }

        /// <summary>Tenths of a metre as "12.4".</summary>
        private string LadderHeightText(int tenths)
        {
            if (tenths >= ladderHeights.Length)
            {
                // Made the first time a ladder goes this high, and kept.
                string[] table = new string[Mathf.Max(tenths + 1, ladderHeights.Length * 2, 64)];
                for (int i = 0; i < table.Length; i++)
                {
                    table[i] = i < ladderHeights.Length
                        ? ladderHeights[i]
                        : (i * 0.1f).ToString("0.0", CultureInfo.InvariantCulture);
                }
                ladderHeights = table;
            }
            return ladderHeights[tenths];
        }

        /// <summary>Tenths of a metre as "12" or "12.5".</summary>
        private static string Metres(int tenths)
        {
            return (tenths * 0.1f).ToString("0.#", CultureInfo.InvariantCulture);
        }
    }
}
