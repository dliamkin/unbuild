using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace NeonCity
{
    // The kiosk on the HUD. A prompt beside the crosshair names the two keys
    // that do something there: E sells the bag, with what it holds and what
    // that fetches, and F opens the shop. The shop is a panel over the
    // paused game with one card for each upgrade: a picture of the item,
    // what the next level makes it, and the price. The picture is a small
    // model made of boxes and prisms, drawn here as filled faces and lines.
    // It turns while the credits cover the price and stands still when they
    // do not, and then a strip under the price says how much is still
    // missing.
    //
    // The mouse is free while the shop is open. The panel itself never hears
    // from it: the game reads the mouse and asks ShopPointedAt what is there.
    public sealed partial class NeonCityHud
    {
        private const string ShopFootKeys = "CLICK / 1 TO 5 BUY · F CLOSE";
        private const string ShopFootPaused = "GAME PAUSED";
        private const string ShopMaxed = "MAX LEVEL";
        private const string AffordDone = "EVERYTHING BOUGHT";

        // In the order of NeonUpgrade.
        private static readonly string[] UpgradeBlurbs =
        {
            "MORE BRICKS PER TRIP", "LESS TIME BETWEEN TAKES",
            "REACH FURTHER AND HIGHER", "QUIETER TAKES WHEN UNSEEN",
            "HIGHER BRICKS PAY MORE"
        };
        private static readonly string[] AffordText = AffordTable();

        private const float ShopPad = 24f;
        private const float CardWidth = 220f;
        private const float CardHeight = 336f;
        private const float CardGap = 12f;
        private const float CardsTop = 76f;
        private const float IconTop = 36f;
        private const float IconHeight = 144f;
        // The foot of a card is one tall button, or the price with the
        // strip that says what is missing under it.
        private const float FootTop = 268f;
        private const float PriceHeight = 30f;
        private const float ShortHeight = 24f;
        private const float FootHeight = PriceHeight + 4f + ShortHeight;
        private const int ShortSegments = 20;
        private const float CloseSize = 26f;
        private const float ShopPanelWidth = ShopPad * 2f + CardWidth * NeonCityGame.UpgradeCount +
                                             CardGap * (NeonCityGame.UpgradeCount - 1);
        private const float ShopPanelHeight = CardsTop + CardHeight + 58f;
        private const float ShopRoom = 16f;             // kept free around the panel
        private const float PromptOpenTime = 0.12f;
        private const float PromptRow = 46f;            // a key of the prompt with its two lines
        private const float PromptLeft = 84f;           // from the crosshair to the prompt
        private const float PromptWidth = 240f;
        private const float SoldNoteTime = 1.6f;        // the prompt says this long what a sale brought
        private const float SoldFlashTime = 0.35f;      // and its key stays lit this long
        private const int SellNothing = 0;
        private const int SellReady = 1;
        private const int SellDone = 2;
        private const float ShopFlashTime = 0.5f;
        private const float ShopPopTime = 0.35f;
        private const float ShopShortTime = 2f;
        private const float ShortShowTime = 0.15f;
        private const float ShortFill = 0.16f;
        private const float ShortFlashFill = 0.5f;
        private const float ShopHotFill = 0.4f;
        private const float ShopDearOpacity = 0.5f;
        private const float ShopDoneOpacity = 0.85f;
        private const int ShopAffordable = 0;
        private const int ShopTooDear = 1;
        private const int ShopSoldOut = 2;

        // Orange: between the yellow of what can be bought and the red of a
        // refusal, and close to the light of the kiosk itself.
        private static readonly Color Caution = new Color32(0xFF, 0x96, 0x2E, 0xFF);

        // The prompt at a kiosk.
        private Plate kioskPrompt;
        private Fader kioskPromptFade;
        private float kioskPromptShow;
        private float kioskPromptTop = -PromptRow;
        private Plate kioskSellKey;
        private Label kioskSellLetter;
        private Label kioskSellTitle;
        private Label kioskSellLine;
        private Label kioskPromptLine;
        private int shownAffordable = -2;
        private int shownSellLook = -1;
        private int shownSellCount = -1;
        private int shownSellWorth = -1;
        private float shownSellFlash = -1f;

        // The shop.
        private VisualElement shopLayer;
        private Plate shopPanel;
        private float shopFit = 1f;
        private Fader shopFade;
        private float shopShow;
        private bool shopShown;
        private Label shopCredits;
        private Label shopNote;
        private int shopNoteKey = -1;
        private int shopCreditsFrom;
        private int shopCreditsTo = -1;
        private float shopCreditsStart = -1000f;
        private int shopCreditsShown = -1;
        private Plate shopCloseBox;
        private Cross shopCloseCross;
        private int shopCloseLook = -1;
        private readonly Plate[] shopCards = new Plate[NeonCityGame.UpgradeCount];
        private readonly ItemIcon[] shopIcons = new ItemIcon[NeonCityGame.UpgradeCount];
        private readonly Pips[] shopPips = new Pips[NeonCityGame.UpgradeCount];
        private readonly Plate[] shopBuyBars = new Plate[NeonCityGame.UpgradeCount];
        private readonly Label[] shopNames = new Label[NeonCityGame.UpgradeCount];
        private readonly Label[] shopLevelLabels = new Label[NeonCityGame.UpgradeCount];
        private readonly Label[] shopEffects = new Label[NeonCityGame.UpgradeCount];
        private readonly Label[] shopBuyLabels = new Label[NeonCityGame.UpgradeCount];
        private readonly Label[] shopLeaves = new Label[NeonCityGame.UpgradeCount];
        // The strip under a price the credits do not cover.
        private readonly Plate[] shopShorts = new Plate[NeonCityGame.UpgradeCount];
        private readonly Fader[] shopShortFades = new Fader[NeonCityGame.UpgradeCount];
        private readonly Label[] shopShortLabels = new Label[NeonCityGame.UpgradeCount];
        private readonly Label[] shopShortShares = new Label[NeonCityGame.UpgradeCount];
        private readonly Pips[] shopShortMeters = new Pips[NeonCityGame.UpgradeCount];
        private readonly float[] shopShortShow = new float[NeonCityGame.UpgradeCount];
        private readonly float[] shopShortFlashes = new float[NeonCityGame.UpgradeCount];
        private readonly int[] shopLevels = Filled(-1);
        private readonly int[] shopStates = Filled(-1);
        private readonly int[] shopMargins = Filled(int.MinValue);
        private readonly int[] shopLooks = Filled(-1);
        private readonly float[] shopFlashes = new float[NeonCityGame.UpgradeCount];
        private readonly float[] shopOpacity = new float[NeonCityGame.UpgradeCount];
        private readonly float[] shopYaw = new float[NeonCityGame.UpgradeCount];
        private readonly float[] shopHover = new float[NeonCityGame.UpgradeCount];

        private static string[] AffordTable()
        {
            string[] table = new string[NeonCityGame.UpgradeCount + 1];
            table[0] = "NONE YOU CAN AFFORD YET";
            for (int i = 1; i < table.Length; i++)
                table[i] = i + " YOU CAN AFFORD";
            return table;
        }

        private static int[] Filled(int value)
        {
            int[] list = new int[NeonCityGame.UpgradeCount];
            for (int i = 0; i < list.Length; i++)
                list[i] = value;
            return list;
        }

        /// <summary>The colour an upgrade is drawn in.</summary>
        private static Color UpgradeColor(int upgrade)
        {
            switch ((NeonUpgrade)upgrade)
            {
                case NeonUpgrade.Bag: return Pink;
                case NeonUpgrade.Scanner: return Cyan;
                case NeonUpgrade.Reach: return new Color32(0x3D, 0xFF, 0xA0, 0xFF);
                case NeonUpgrade.Silencer: return new Color32(0xB4, 0x7C, 0xFF, 0xFF);
                default: return Lime;
            }
        }

        // ---- Building ----------------------------------------------------

        /// <summary>
        /// Beside the crosshair at an open kiosk: the two keys that do
        /// something there, one above the other.
        /// </summary>
        private void BuildKioskPrompt()
        {
            VisualElement centre = Layer(playLayer);
            kioskPrompt = Track(new Plate
            {
                Under = WithAlpha(PlateColor, DarkAlpha(0.7f)), Chamfer = PlateChamfer,
                Border = PlateEdge, BorderWidth = 1f,
                Corners = Plate.TopRight, Rail = Yellow, RailWidth = 2f
            });
            kioskPrompt.style.position = Position.Absolute;
            kioskPrompt.style.left = Length.Percent(50f);
            kioskPrompt.style.top = Length.Percent(50f);
            kioskPrompt.style.marginLeft = PromptLeft;
            kioskPrompt.style.marginTop = kioskPromptTop;
            kioskPrompt.style.width = PromptWidth;
            kioskPrompt.style.height = PromptRow * 2f;
            centre.Add(kioskPrompt);
            kioskPromptFade = new Fader(kioskPrompt);
            kioskPromptFade.Set(0f);

            // The hand comes first: it is what the bricks were carried here for.
            kioskSellKey = PromptKey(kioskPrompt, 0f, "E", out kioskSellLetter);
            kioskSellTitle = Text(kioskPrompt, monoMedium, 11f, Ink, 3.3f, "SELL");
            Place(kioskSellTitle, 50f, 8f);
            kioskSellLine = Text(kioskPrompt, monoRegular, 10f, Muted, 1.1f, LabelEmpty);
            Place(kioskSellLine, 50f, 26f);

            Hairline(kioskPrompt, 14f, PromptRow, PromptWidth - 28f, WithAlpha(Ink, LightAlpha(0.16f)));

            PromptKey(kioskPrompt, PromptRow, "F", out _);
            Label title = Text(kioskPrompt, monoMedium, 11f, Ink, 3.3f, "UPGRADES");
            Place(title, 50f, PromptRow + 8f);
            kioskPromptLine = Text(kioskPrompt, monoRegular, 10f, Muted, 1.1f, AffordText[0]);
            Place(kioskPromptLine, 50f, PromptRow + 26f);
        }

        /// <summary>The box with a key's letter in it, at the head of a row of the prompt.</summary>
        private Plate PromptKey(VisualElement prompt, float top, string name, out Label letter)
        {
            Plate key = Track(new Plate
            {
                Fill = WithAlpha(Yellow, LightAlpha(0.14f)), Border = Yellow, BorderWidth = 1f
            });
            Place(key, 14f, top + 11f, 24f, 24f);
            prompt.Add(key);
            letter = Text(key, oxSemiBold, 14f, Yellow, 0f, name);
            Place(letter, 0f, 3f, 24f, float.NaN);
            letter.style.unityTextAlign = TextAnchor.UpperCenter;
            return key;
        }

        /// <summary>The shop: a card for every upgrade, with its picture.</summary>
        private void BuildShop()
        {
            shopLayer = Layer(root);
            shopLayer.style.backgroundColor = new Color(0f, 0f, 0f, DarkAlpha(0.7f));
            shopLayer.style.justifyContent = Justify.Center;
            shopLayer.style.alignItems = Align.Center;
            shopFade = new Fader(shopLayer);
            shopFade.Set(0f);

            Plate panel = Track(new Plate
            {
                Fill = WithAlpha(PanelColor, DarkAlpha(0.96f)), Border = Yellow, BorderWidth = 1.5f,
                Chamfer = 12f, Corners = Plate.TopLeft | Plate.BottomRight
            });
            panel.style.width = ShopPanelWidth;
            panel.style.height = ShopPanelHeight;
            shopLayer.Add(panel);
            shopPanel = panel;

            Scanlines lines = Track(new Scanlines { Tint = WithAlpha(Ink, LightAlpha(0.07f)) });
            Place(lines, 2f, 2f, ShopPanelWidth - 4f, ShopPanelHeight - 4f);
            panel.Add(lines);

            Label title = Text(panel, oxSemiBold, 22f, Yellow, 4.4f, "KIOSK · UPGRADES");
            Place(title, ShopPad, 24f);

            // The cross is for the mouse. F and Escape do the same.
            shopCloseBox = Track(new Plate { Border = WithAlpha(Ink, LightAlpha(0.5f)), BorderWidth = 1f });
            Place(shopCloseBox, ShopPanelWidth - ShopPad - CloseSize, 23f, CloseSize, CloseSize);
            panel.Add(shopCloseBox);
            shopCloseCross = Track(new Cross());
            Place(shopCloseCross, 0f, 0f, CloseSize, CloseSize);
            shopCloseBox.Add(shopCloseCross);

            VisualElement purse = Box(panel);
            purse.style.position = Position.Absolute;
            purse.style.right = ShopPad + CloseSize + 18f;
            purse.style.top = 21f;
            purse.style.flexDirection = FlexDirection.Row;
            purse.style.alignItems = Align.FlexEnd;
            Label purseLabel = Text(purse, monoMedium, 11f, Muted, 3.3f, "CREDITS");
            purseLabel.style.marginRight = 10f;
            purseLabel.style.marginBottom = 5f;
            shopCredits = Text(purse, oxMedium, 26f, Yellow, 0.9f, "0");

            Hairline(panel, ShopPad, 60f, ShopPanelWidth - ShopPad * 2f, WithAlpha(Ink, LightAlpha(0.25f)));

            for (int i = 0; i < shopCards.Length; i++)
            {
                // The card is a plate so that it can flash.
                float cardLeft = ShopPad + i * (CardWidth + CardGap);
                Plate card = Track(new Plate
                {
                    Under = WithAlpha(Ink, LightAlpha(0.06f)), Border = PlateEdge, BorderWidth = 1f,
                    Chamfer = PlateChamfer, Corners = Plate.TopRight | Plate.BottomLeft
                });
                Place(card, cardLeft, CardsTop, CardWidth, CardHeight);
                panel.Add(card);
                shopCards[i] = card;
                shopOpacity[i] = 1f;

                Plate key = Track(new Plate { Border = WithAlpha(Ink, LightAlpha(0.5f)), BorderWidth = 1f });
                Place(key, 12f, 12f, 22f, 22f);
                card.Add(key);
                Label digit = Text(key, monoMedium, 12f, Ink, 0f, Digits[i + 1]);
                Place(digit, 0f, 3f, 22f, float.NaN);
                digit.style.unityTextAlign = TextAnchor.UpperCenter;

                shopLevelLabels[i] = Text(card, monoRegular, 10f, Muted, 1.1f, "");
                shopLevelLabels[i].style.position = Position.Absolute;
                shopLevelLabels[i].style.right = 12f;
                shopLevelLabels[i].style.top = 17f;

                // The picture lies on the panel, not on the card. Its faces
                // cover each other, which only works while they are solid, and
                // a card that is too dear is faded as a whole.
                ItemIcon icon = Track(new ItemIcon { Model = IconModels.Get(i) });
                Place(icon, cardLeft + 10f, CardsTop + IconTop, CardWidth - 20f, IconHeight);
                panel.Add(icon);
                shopIcons[i] = icon;

                shopNames[i] = Text(card, oxSemiBold, 18f, Ink, 3.6f, UpgradeNames[i]);
                Place(shopNames[i], 0f, 183f, CardWidth, float.NaN);
                shopNames[i].style.unityTextAlign = TextAnchor.UpperCenter;
                Label blurb = Text(card, monoRegular, 10f, Muted, 1.1f, UpgradeBlurbs[i]);
                Place(blurb, 0f, 209f, CardWidth, float.NaN);
                blurb.style.unityTextAlign = TextAnchor.UpperCenter;

                Pips pips = Track(new Pips
                {
                    Lit = UpgradeColor(i), Unlit = WithAlpha(Ink, LightAlpha(0.16f))
                });
                Place(pips, 12f, 230f, CardWidth - 24f, 5f);
                card.Add(pips);
                shopPips[i] = pips;

                shopEffects[i] = Text(card, monoMedium, 12f, Ink, 0.6f, "");
                Place(shopEffects[i], 0f, 244f, CardWidth, float.NaN);
                shopEffects[i].style.unityTextAlign = TextAnchor.UpperCenter;

                // The foot of the card. An item the credits cover has one
                // tall button there, and a click on it buys. One they do not
                // cover has only its price in the box, which is lower then.
                float barWidth = CardWidth - 24f;
                Plate bar = Track(new Plate
                {
                    BorderWidth = 1f, Chamfer = 5f, Corners = Plate.TopLeft | Plate.BottomRight
                });
                Place(bar, 12f, FootTop, barWidth, FootHeight);
                card.Add(bar);
                shopBuyBars[i] = bar;

                shopBuyLabels[i] = Text(bar, oxSemiBold, 14f, Yellow, 2.4f, "");
                Place(shopBuyLabels[i], 0f, 12f, barWidth, float.NaN);
                shopBuyLabels[i].style.unityTextAlign = TextAnchor.UpperCenter;
                shopLeaves[i] = Text(bar, monoRegular, 10f, Muted, 1.1f, "");
                Place(shopLeaves[i], 0f, 35f, barWidth, float.NaN);
                shopLeaves[i].style.unityTextAlign = TextAnchor.UpperCenter;

                // Under a price the credits do not cover: how much is still
                // missing, and how far along they are. Like the picture it
                // lies on the panel, because it is the one thing about a
                // faded card that must not fade.
                Plate shortfall = Track(new Plate
                {
                    Fill = WithAlpha(Caution, LightAlpha(ShortFill)),
                    Border = WithAlpha(Caution, LightAlpha(0.7f)), BorderWidth = 1f,
                    Chamfer = 5f, Corners = Plate.BottomRight, Rail = Caution, RailWidth = 2f
                });
                Place(shortfall, cardLeft + 12f, CardsTop + FootTop + PriceHeight + 4f, barWidth, ShortHeight);
                panel.Add(shortfall);
                shopShorts[i] = shortfall;
                shopShortFades[i] = new Fader(shortfall);
                shopShortFades[i].Set(0f);

                shopShortLabels[i] = Text(shortfall, monoMedium, 10f, Caution, 1.1f, "");
                Place(shopShortLabels[i], 10f, 3f);
                shopShortShares[i] = Text(shortfall, monoRegular, 10f, Caution, 1.1f, "");
                shopShortShares[i].style.position = Position.Absolute;
                shopShortShares[i].style.right = 8f;
                shopShortShares[i].style.top = 3f;
                Pips meter = Track(new Pips
                {
                    Lit = Caution, Unlit = WithAlpha(Caution, LightAlpha(0.32f))
                });
                Place(meter, 10f, 17f, barWidth - 18f, 4f);
                shortfall.Add(meter);
                shopShortMeters[i] = meter;
            }

            float foot = CardsTop + CardHeight;
            Hairline(panel, ShopPad, foot + 12f, ShopPanelWidth - ShopPad * 2f, WithAlpha(Ink, LightAlpha(0.25f)));
            Label keys = Text(panel, monoRegular, 11f, Muted, 1.65f, ShopFootKeys);
            Place(keys, ShopPad, foot + 27f);
            shopNote = Text(panel, monoRegular, 11f, Muted, 1.65f, ShopFootPaused);
            shopNote.style.position = Position.Absolute;
            shopNote.style.right = ShopPad;
            shopNote.style.top = foot + 27f;
        }

        /// <summary>
        /// On a small window, or with a large HUD, the cards do not all fit
        /// beside each other. The whole panel is drawn smaller then.
        /// </summary>
        private void FitShop()
        {
            if (shopPanel == null || hudTexture == null) return;
            float fit = Mathf.Min(1f, Mathf.Min(
                (hudTexture.width / panelScale - 2f * ShopRoom) / ShopPanelWidth,
                (hudTexture.height / panelScale - 2f * ShopRoom) / ShopPanelHeight));
            if (Mathf.Approximately(fit, shopFit)) return;
            shopFit = fit;
            shopPanel.style.scale = new Scale(new Vector3(fit, fit, 1f));
        }

        /// <summary>
        /// The prompt is centred on the crosshair. In a low window that
        /// would put it into the plate with the bag and the credits, and
        /// there it hangs as much lower as it takes to stay clear.
        /// </summary>
        private void FitKioskPrompt()
        {
            if (kioskPrompt == null || hudTexture == null) return;
            float width = hudTexture.width / panelScale;
            float height = hudTexture.height / panelScale;
            float top = -PromptRow;
            if (width * 0.5f + PromptLeft + PromptWidth > width - Margin - PlateWidth)
            {
                float plateEnds = Margin + PlateHeight + BagPlateGap + BagPlateHeight;
                top = Mathf.Max(top, plateEnds + BagPlateGap - height * 0.5f);
            }
            if (Mathf.Approximately(top, kioskPromptTop)) return;
            kioskPromptTop = top;
            kioskPrompt.style.marginTop = top;
        }

        // ---- Per-frame update --------------------------------------------

        private void RefreshKioskPrompt(float now, float deltaTime, NeonGameMode mode, bool snap)
        {
            bool show = mode == NeonGameMode.Play && !game.InventoryOpen && !game.ShopOpen &&
                        !game.Hidden && game.AimingAtKiosk && game.KioskOpen;
            kioskPromptShow = snap ? (show ? 1f : 0f)
                : Mathf.MoveTowards(kioskPromptShow, show ? 1f : 0f, deltaTime / PromptOpenTime);
            kioskPromptFade.Set(kioskPromptShow);
            if (kioskPromptShow <= 0f) return;

            // E: what the bag holds and what that fetches. With nothing in
            // it the row goes dim, except just after a sale, when it says
            // what the sale brought.
            int count = game.BagCount;
            float sinceSale = now - game.LastSaleTime;
            int look = count > 0 ? SellReady
                : sinceSale < SoldNoteTime ? SellDone
                : SellNothing;
            int worth = look == SellReady ? game.BagWorth
                : look == SellDone ? game.LastSaleCredits
                : 0;
            bool lit = look != SellNothing;
            if (look != shownSellLook || count != shownSellCount || worth != shownSellWorth)
            {
                shownSellLook = look;
                shownSellCount = count;
                shownSellWorth = worth;
                shownSellFlash = -1f;
                kioskSellLine.text = look == SellReady
                    ? count + (count == 1 ? " BRICK · " : " BRICKS · ") + worth + " CR"
                    : look == SellDone ? "SOLD · +" + worth + " CR"
                    : LabelEmpty;
                kioskSellLine.style.color = lit ? Yellow : Muted;
                kioskSellTitle.style.color = lit ? Ink : Muted;
                kioskSellKey.SetBorder(lit ? Yellow : WithAlpha(Muted, LightAlpha(0.45f)));
            }

            // The key lights up for the moment it did something. Its letter
            // goes white with it: anything darker would drown in the glow.
            float flash = 1f - Mathf.Clamp01(sinceSale / SoldFlashTime);
            if (!Mathf.Approximately(flash, shownSellFlash))
            {
                shownSellFlash = flash;
                kioskSellKey.SetFill(WithAlpha(
                    Yellow, LightAlpha(Mathf.Lerp(lit ? 0.14f : 0f, 0.6f, flash))));
                kioskSellLetter.style.color = Color.Lerp(lit ? Yellow : Muted, Ink, flash);
            }

            // F: whether the trip into the shop is worth it.
            int credits = game.Credits;
            int affordable = 0;
            bool anyLeft = false;
            for (int i = 0; i < NeonCityGame.UpgradeCount; i++)
            {
                int price = game.UpgradePrice((NeonUpgrade)i);
                if (price < 0) continue;
                anyLeft = true;
                if (credits >= price) affordable++;
            }

            int shown = anyLeft ? affordable : -1;
            if (shown == shownAffordable) return;
            shownAffordable = shown;
            kioskPromptLine.text = shown < 0 ? AffordDone : AffordText[shown];
            kioskPromptLine.style.color = shown > 0 ? Yellow : Muted;
        }

        /// <summary>
        /// The shop of a kiosk. A card whose price the credits cover is lit
        /// and its item turns. One that is too dear is dimmed and its item
        /// stands still. A card flashes yellow when it is bought and red when
        /// the credits do not cover it.
        /// </summary>
        private void RefreshShop(float now, float deltaTime, NeonGameMode mode, bool snap)
        {
            bool open = game.ShopOpen && mode == NeonGameMode.Play;
            bool opened = (open && !shopShown) || snap;
            shopShown = open;
            shopShow = snap ? (open ? 1f : 0f)
                            : Mathf.MoveTowards(shopShow, open ? 1f : 0f, deltaTime / InventoryOpenTime);
            shopFade.Set(shopShow);
            if (shopShow <= 0f) return;

            // Credits count down to what a purchase left.
            int credits = game.Credits;
            if (opened || shopCreditsTo < 0)
            {
                shopCreditsFrom = credits;
                shopCreditsTo = credits;
            }
            else if (credits != shopCreditsTo)
            {
                shopCreditsFrom = shopCreditsShown;
                shopCreditsTo = credits;
                shopCreditsStart = now;
            }
            float t = Mathf.Clamp01((now - shopCreditsStart) / CreditsCountTime);
            int value = Mathf.RoundToInt(Mathf.Lerp(shopCreditsFrom, shopCreditsTo, t * (2f - t)));
            if (value != shopCreditsShown)
            {
                shopCreditsShown = value;
                shopCredits.text = value.ToString(CultureInfo.InvariantCulture);
            }

            // What the mouse is over lights up: the cross here, a price below.
            int pointed = open ? game.ShopPointed : NeonCityGame.ShopNothing;
            int closeLook = pointed == NeonCityGame.ShopClose ? 1 : 0;
            if (closeLook != shopCloseLook)
            {
                shopCloseLook = closeLook;
                bool hot = closeLook == 1;
                shopCloseBox.SetBorder(hot ? Yellow : WithAlpha(Ink, LightAlpha(0.5f)));
                shopCloseBox.SetFill(hot ? WithAlpha(Yellow, LightAlpha(0.14f)) : Color.clear);
                shopCloseCross.SetColor(hot ? Yellow : Ink);
            }

            float turn = 360f / Mathf.Max(config.ShopSpinTime, 0.1f) * deltaTime;
            for (int i = 0; i < shopCards.Length; i++)
            {
                NeonUpgrade upgrade = (NeonUpgrade)i;
                int level = game.UpgradeLevel(upgrade);
                int price = game.UpgradePrice(upgrade);
                int state = price < 0 ? ShopSoldOut : credits >= price ? ShopAffordable : ShopTooDear;
                // What is missing for it, or what buying it would leave.
                int margin = state == ShopTooDear ? price - credits
                    : state == ShopAffordable ? credits - price
                    : 0;
                Color hue = UpgradeColor(i);

                if (level != shopLevels[i])
                {
                    shopLevels[i] = level;
                    int top = game.UpgradeMaxLevel(upgrade);
                    float current = game.UpgradeValue(upgrade);
                    shopEffects[i].text = price < 0
                        ? UpgradeAmount(upgrade, current)
                        : UpgradeText(upgrade, current) + " > " +
                          UpgradeAmount(upgrade, game.UpgradeValueAt(upgrade, level + 1));
                    shopLevelLabels[i].text = "LEVEL " + level + " / " + top;
                    shopPips[i].Set(level, top);
                    // The price went up with the level.
                    shopStates[i] = -1;
                }

                bool dear = state == ShopTooDear;
                if (state != shopStates[i] || margin != shopMargins[i])
                {
                    shopMargins[i] = margin;
                    shopBuyLabels[i].text = state == ShopSoldOut ? ShopMaxed
                        : dear ? price + " CR"
                        : "BUY · " + price + " CR";
                    shopLeaves[i].text = state == ShopAffordable ? "LEAVES " + margin + " CR" : "";
                    if (dear)
                    {
                        // How far the credits have come towards the price.
                        float share = price > 0 ? Mathf.Clamp01((float)credits / price) : 0f;
                        shopShortLabels[i].text = margin + " CR TO GO";
                        shopShortShares[i].text = Mathf.FloorToInt(share * 100f) + " %";
                        shopShortMeters[i].Set(Mathf.FloorToInt(share * ShortSegments), ShortSegments);
                    }

                    if (state != shopStates[i])
                    {
                        shopStates[i] = state;
                        shopLooks[i] = -1;
                        // The box is a button over the whole foot, or only as tall as a price.
                        shopBuyBars[i].style.height = dear ? PriceHeight : FootHeight;
                        shopBuyLabels[i].style.top = dear ? 7f : state == ShopAffordable ? 12f : 20f;
                    }
                }

                int look = state * 2 + (pointed == i ? 1 : 0);
                if (look != shopLooks[i])
                {
                    shopLooks[i] = look;
                    bool hot = pointed == i;
                    bool buyable = state == ShopAffordable;
                    bool lit = hot && buyable;
                    // Under the mouse a button lights up: more of its colour
                    // inside, a heavier edge, and the writing goes white. The
                    // writing cannot go dark instead, because everything
                    // around it glows and the glow would lie over it.
                    shopBuyLabels[i].style.color = state == ShopSoldOut ? Cyan
                        : dear || lit ? Ink
                        : Yellow;
                    shopLeaves[i].style.color = lit ? Ink : Muted;
                    shopNames[i].style.color = dear ? Muted : Ink;
                    shopCards[i].SetBorder(buyable ? WithAlpha(hue, LightAlpha(0.9f))
                        : state == ShopSoldOut ? WithAlpha(hue, LightAlpha(0.55f))
                        : PlateEdge);
                    shopBuyBars[i].SetBorder(buyable ? Yellow
                        : state == ShopSoldOut ? WithAlpha(Cyan, LightAlpha(0.6f))
                        : WithAlpha(Muted, LightAlpha(hot ? 0.95f : 0.45f)));
                    shopBuyBars[i].SetBorderWidth(lit ? 2f : 1f);
                    shopBuyBars[i].SetFill(buyable
                        ? WithAlpha(Yellow, LightAlpha(lit ? ShopHotFill : 0.14f))
                        : Color.clear);
                    shopShorts[i].SetBorder(WithAlpha(Caution, LightAlpha(hot ? 1f : 0.7f)));
                }

                float bought = game.LastPurchase == upgrade
                    ? 1f - Mathf.Clamp01((now - game.LastPurchaseTime) / ShopFlashTime) : 0f;
                float declined = game.LastDecline == upgrade
                    ? 1f - Mathf.Clamp01((now - game.LastDeclineTime) / ShopFlashTime) : 0f;
                float flash = Mathf.Max(bought, declined);
                if (!Mathf.Approximately(flash, shopFlashes[i]))
                {
                    shopFlashes[i] = flash;
                    shopCards[i].SetFill(bought >= declined
                        ? WithAlpha(Yellow, LightAlpha(0.32f * flash))
                        : WithAlpha(Red, LightAlpha(0.45f * flash)));
                }

                // A card that is too dear lights up for the moment it says no.
                float opacity = state == ShopTooDear ? Mathf.Lerp(ShopDearOpacity, 1f, declined)
                    : state == ShopSoldOut ? ShopDoneOpacity
                    : 1f;
                if (Mathf.Abs(opacity - shopOpacity[i]) > 0.004f)
                {
                    shopOpacity[i] = opacity;
                    shopCards[i].style.opacity = opacity;
                }

                // The strip that says what is missing is there while
                // something is, and it answers a refusal by lighting up.
                shopShortShow[i] = opened ? (dear ? 1f : 0f)
                    : Mathf.MoveTowards(shopShortShow[i], dear ? 1f : 0f, deltaTime / ShortShowTime);
                shopShortFades[i].Set(shopShortShow[i]);
                if (!Mathf.Approximately(declined, shopShortFlashes[i]))
                {
                    shopShortFlashes[i] = declined;
                    shopShorts[i].SetFill(
                        WithAlpha(Caution, LightAlpha(Mathf.Lerp(ShortFill, ShortFlashFill, declined))));
                    // The writing goes white with it, to stay ahead of what it is on.
                    Color writing = Color.Lerp(Caution, Ink, declined);
                    shopShortLabels[i].style.color = writing;
                    shopShortShares[i].style.color = writing;
                }

                // The item turns while it can be bought. When it no longer
                // can, it runs on to the angle it rests at and stops there.
                float rest = shopIcons[i].Model.RestYaw;
                if (opened)
                {
                    shopYaw[i] = rest;
                    shopHover[i] = 0f;
                }
                bool spin = open && state == ShopAffordable;
                if (spin)
                {
                    shopYaw[i] = Mathf.Repeat(shopYaw[i] + turn, 360f);
                }
                else if (shopYaw[i] != rest)
                {
                    float left = Mathf.Repeat(rest - shopYaw[i], 360f);
                    shopYaw[i] = turn >= left ? rest : Mathf.Repeat(shopYaw[i] + turn, 360f);
                }
                shopHover[i] = Mathf.MoveTowards(shopHover[i], spin ? 1f : 0f, deltaTime / 0.3f);
                float lift = shopHover[i] * 0.035f * Mathf.Sin(now * 3.2f + i * 1.7f);

                // Bought, it swells once, by as much as its frame has room for.
                float pop = game.LastPurchase == upgrade
                    ? Mathf.Clamp01((now - game.LastPurchaseTime) / ShopPopTime) : 1f;
                float zoom = 1f + 0.12f * Mathf.Sin(Mathf.PI * pop);

                // Too dear, it loses most of its colour and its light. It
                // keeps them for the moment it was bought or refused.
                Color tint = hue;
                if (state == ShopTooDear)
                {
                    Color faded = Color.Lerp(PanelColor, Color.Lerp(hue, Muted, 0.6f), ShopDearOpacity);
                    tint = Color.Lerp(faded, hue, flash);
                }
                shopIcons[i].Pose(shopYaw[i], lift, zoom, tint);
            }

            // After a purchase the credits did not cover, the foot of the
            // panel says how much is missing.
            int decline = (int)game.LastDecline;
            int lacking = now - game.LastDeclineTime < ShopShortTime
                ? Mathf.Max(0, game.UpgradePrice(game.LastDecline) - credits)
                : 0;
            int noteKey = lacking > 0 ? lacking * NeonCityGame.UpgradeCount + decline : 0;
            if (noteKey != shopNoteKey)
            {
                shopNoteKey = noteKey;
                shopNote.text = lacking > 0
                    ? lacking + " CR SHORT FOR THE " + UpgradeNames[decline]
                    : ShopFootPaused;
                shopNote.style.color = lacking > 0 ? Caution : Muted;
            }
        }

        /// <summary>
        /// What a position on the screen is over in the shop: the number of
        /// an upgrade on the foot of that upgrade's card, the cross, or
        /// nothing. The game asks this for the mouse.
        /// </summary>
        private int ShopPointedAt(Vector2 screenPosition)
        {
            if (!shopShown || hudTexture == null) return NeonCityGame.ShopNothing;

            // The texture covers the camera's view, and the panel starts at
            // its top left corner. The screen starts at the bottom left.
            Rect view = mainCamera.pixelRect;
            if (view.width < 1f || view.height < 1f) return NeonCityGame.ShopNothing;
            Vector2 point = new Vector2(
                (screenPosition.x - view.x) / view.width * hudTexture.width,
                (1f - (screenPosition.y - view.y) / view.height) * hudTexture.height) / panelScale;

            for (int i = 0; i < shopBuyBars.Length; i++)
            {
                // The whole foot of a card answers, the strip under a price included.
                Rect foot = shopBuyBars[i].worldBound;
                foot.height = FootHeight * shopFit;
                if (foot.Contains(point)) return i;
            }
            return shopCloseBox.worldBound.Contains(point) ? NeonCityGame.ShopClose : NeonCityGame.ShopNothing;
        }

        /// <summary>An upgrade's value as the shop and the inventory write it.</summary>
        private static string UpgradeText(NeonUpgrade upgrade, float value)
        {
            CultureInfo plain = CultureInfo.InvariantCulture;
            switch (upgrade)
            {
                case NeonUpgrade.Bag: return Mathf.RoundToInt(value).ToString(plain);
                case NeonUpgrade.Scanner: return value.ToString("0.00", plain);
                case NeonUpgrade.Reach: return value.ToString("0.0", plain);
                case NeonUpgrade.Silencer: return "+" + value.ToString("0.0", plain);
                // Nothing until the first one is bought.
                default: return value > 0f ? value.ToString("0.#", plain) : "NONE";
            }
        }

        /// <summary>The same with its unit, as in "6.5 M".</summary>
        private static string UpgradeAmount(NeonUpgrade upgrade, float value)
        {
            string text = UpgradeText(upgrade, value);
            bool nothing = upgrade == NeonUpgrade.Ladder && value <= 0f;
            return nothing ? text : text + UpgradeUnits[(int)upgrade];
        }

        // ---- Drawn elements ----------------------------------------------

        /// <summary>One slanted mark for every level of an upgrade. The bought ones are lit.</summary>
        private sealed class Pips : VisualElement
        {
            private const float Slant = 0.364f;   // tan 20 degrees
            private const float Gap = 3f;

            public Color Lit;
            public Color Unlit;
            private int total;
            private int lit;

            public Pips()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
            }

            public void Set(int litCount, int count)
            {
                if (litCount == lit && count == total) return;
                lit = litCount;
                total = count;
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context)
            {
                if (total <= 0) return;
                float pixels = Shapes.PixelsPerUnit(this);
                Vector2 origin = Shapes.PixelOrigin(this, pixels);
                float height = Shapes.Snap(layout.height, pixels);
                float slant = height * Slant;
                float gap = Shapes.Snap(Gap, pixels);
                float width = (layout.width - slant - gap * (total - 1)) / total;
                if (width <= 0f) return;

                Vector2[] points = Shapes.Points;
                for (int i = 0; i < total; i++)
                {
                    float x = origin.x + i * (width + gap);
                    points[0] = new Vector2(x + slant, origin.y);
                    points[1] = new Vector2(x + width + slant, origin.y);
                    points[2] = new Vector2(x + width, origin.y + height);
                    points[3] = new Vector2(x, origin.y + height);
                    Shapes.Fill(context, 4, i < lit ? Lit : Unlit, pixels);
                }
            }
        }

        /// <summary>The cross in the box that closes the shop.</summary>
        private sealed class Cross : VisualElement
        {
            private Color color = Ink;

            public Cross()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
            }

            public void SetColor(Color value)
            {
                if (value == color) return;
                color = value;
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context)
            {
                Rect box = layout;
                if (box.width < 4f || box.height < 4f) return;

                float pixels = Shapes.PixelsPerUnit(this);
                Vector2 middle = box.size * 0.5f;
                float arm = Mathf.Min(box.width, box.height) * 0.2f;
                float width = Mathf.Max(1.5f, 1f / pixels);
                IconBatch.Begin(pixels);
                IconBatch.Line(middle - new Vector2(arm, arm), middle + new Vector2(arm, arm), width, color);
                IconBatch.Line(middle + new Vector2(-arm, arm), middle + new Vector2(arm, -arm), width, color);
                IconBatch.Flush(context);
            }
        }

        /// <summary>The picture of an item: its model, seen from an angle that can change every frame.</summary>
        private sealed class ItemIcon : VisualElement
        {
            public IconModel Model;
            private float yaw;
            private float lift;
            private float zoom = 1f;
            private Color tint = Color.white;

            public ItemIcon()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
            }

            /// <summary>Turned by so many degrees, raised by so much of its own size, and in this colour.</summary>
            public void Pose(float yawDegrees, float raised, float zoomed, Color color)
            {
                if (Mathf.Abs(yawDegrees - yaw) < 0.01f && Mathf.Abs(raised - lift) < 0.0005f &&
                    Mathf.Abs(zoomed - zoom) < 0.0005f && color == tint)
                {
                    return;
                }
                yaw = yawDegrees;
                lift = raised;
                zoom = zoomed;
                tint = color;
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context)
            {
                Rect box = layout;
                if (Model == null || box.width < 8f || box.height < 8f) return;

                // The model is two units across at the most. With its stand
                // it is about one and three quarters tall, and the middle of
                // that is a little under the middle of the model.
                float pixels = Shapes.PixelsPerUnit(this);
                float fit = Mathf.Min(box.width / 2.35f, box.height / 1.74f);
                IconBatch.Begin(pixels);
                Model.Draw(new Vector2(box.width * 0.5f, box.height * 0.5f - 0.135f * fit), fit * zoom,
                           yaw, lift, tint, pixels);
                IconBatch.Flush(context);
            }
        }

        /// <summary>
        /// A small solid model made of convex pieces with flat faces. Every
        /// piece but the first is attached to another one across a plane, and
        /// that plane decides the order the pieces are painted in: a piece on
        /// the viewer's side of its plane goes over the piece it is attached
        /// to, a piece on the far side goes under it. No depth buffer is
        /// needed for that, and nothing ever shows through.
        /// </summary>
        private sealed class IconModel
        {
            public const int Body = 0;      // dark, like the walls of the city
            public const int Accent = 1;    // lit from inside
            public const int Hollow = 2;    // an opening

            private const float Pitch = 16f;        // degrees the viewer looks down by
            private const float Distance = 7f;      // from the viewer to the middle of the model
            private const int RimPoints = 12;
            private const int RimMarks = 4;

            private static readonly float CosPitch = Mathf.Cos(Pitch * Mathf.Deg2Rad);
            private static readonly float SinPitch = Mathf.Sin(Pitch * Mathf.Deg2Rad);
            private static readonly Vector3 Light = new Vector3(-0.35f, 0.75f, 0.55f).normalized;
            private static readonly Vector3 Eye = new Vector3(0f, 0f, Distance);

            /// <summary>The angle it shows its best side at, in degrees.</summary>
            public float RestYaw;

            public Vector3[] Points;
            public int[] FaceStart;         // face f is FacePoints[FaceStart[f]] up to FaceStart[f + 1]
            public int[] FacePoints;
            public Vector3[] FaceNormals;
            public int[] EdgeA;
            public int[] EdgeB;
            public int[] EdgeFaceA;
            public int[] EdgeFaceB;
            public int[] PieceFaceStart;    // piece p owns the faces from PieceFaceStart[p] up to PieceFaceStart[p + 1]
            public int[] PieceEdgeStart;
            public int[] PieceStyle;
            public Vector3[] PieceMiddle;
            public Vector3[] PiecePlanePoint;
            public Vector3[] PiecePlaneNormal;
            public int[][] PieceChildren;
            public float BaseY;
            public float BaseRadius;

            // Scratch for one drawing. The panel draws on one thread.
            private static Vector3[] viewPoints = new Vector3[0];
            private static Vector2[] screenPoints = new Vector2[0];
            private static bool[] faceShown = new bool[0];
            private static float[] pieceNear = new float[0];
            private static bool[] pieceOver = new bool[0];
            private static int[] order = new int[0];
            private static int orderCount;
            private static readonly Vector2[] rim = new Vector2[RimPoints];

            /// <summary>Makes room in the scratch lists for this model.</summary>
            public void Reserve()
            {
                if (viewPoints.Length < Points.Length)
                {
                    viewPoints = new Vector3[Points.Length];
                    screenPoints = new Vector2[Points.Length];
                }
                if (faceShown.Length < FaceNormals.Length)
                    faceShown = new bool[FaceNormals.Length];
                if (order.Length < PieceStyle.Length)
                {
                    pieceNear = new float[PieceStyle.Length];
                    pieceOver = new bool[PieceStyle.Length];
                    order = new int[PieceStyle.Length];
                }
            }

            /// <summary>Turns a point of the model to where the viewer sees it: +X right, +Y up, +Z nearer.</summary>
            private static Vector3 Turn(Vector3 point, float cosYaw, float sinYaw)
            {
                float x = point.x * cosYaw + point.z * sinYaw;
                float z = point.z * cosYaw - point.x * sinYaw;
                return new Vector3(x, point.y * CosPitch - z * SinPitch, point.y * SinPitch + z * CosPitch);
            }

            private static Vector2 Project(Vector3 view, Vector2 centre, float scale)
            {
                float size = scale * Distance / (Distance - view.z);
                return new Vector2(centre.x + view.x * size, centre.y - view.y * size);
            }

            /// <summary>
            /// Adds the model to the batch. The centre and the scale are in
            /// panel units, the yaw in degrees, the lift in the model's own
            /// units.
            /// </summary>
            public void Draw(Vector2 centre, float scale, float yaw, float lift, Color tint, float pixels)
            {
                float radians = yaw * Mathf.Deg2Rad;
                float cosYaw = Mathf.Cos(radians);
                float sinYaw = Mathf.Sin(radians);
                Vector3 raise = new Vector3(0f, lift, 0f);

                Color dark = PanelColor;
                Color32 bodyShade = Color.Lerp(dark, tint, 0.07f);
                Color32 bodyLit = Color.Lerp(dark, tint, 0.3f);
                Color32 accentShade = Color.Lerp(tint, dark, 0.4f);
                Color32 accentLit = Color.Lerp(tint, Color.white, 0.4f);
                Color32 hollow = Color.Lerp(Color.black, dark, 0.6f);
                Color32 edge = tint;
                Color32 outline = Color.Lerp(tint, Color.white, 0.35f);
                Color32 standFill = WithAlpha(Color.Lerp(dark, tint, 0.06f), DarkAlpha(0.85f));
                Color32 standEdge = WithAlpha(tint, LightAlpha(0.6f));

                // A line is at least one device pixel wide, or it would flicker as it turns.
                float thin = Mathf.Max(1.1f, 1f / pixels);
                float wide = thin * 1.5f;

                // The stand it floats over turns with it.
                for (int i = 0; i < RimPoints; i++)
                {
                    float angle = i * (2f * Mathf.PI / RimPoints);
                    Vector3 point = new Vector3(Mathf.Cos(angle) * BaseRadius, BaseY, Mathf.Sin(angle) * BaseRadius);
                    rim[i] = Project(Turn(point, cosYaw, sinYaw), centre, scale);
                    IconBatch.Points[i] = rim[i];
                }
                IconBatch.Polygon(RimPoints, standFill);
                for (int i = 0; i < RimPoints; i++)
                    IconBatch.Line(rim[i], rim[(i + 1) % RimPoints], thin, standEdge);
                for (int i = 0; i < RimMarks; i++)
                {
                    float angle = (i + 0.5f) * (2f * Mathf.PI / RimMarks);
                    Vector3 spoke = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                    Vector3 from = spoke * (BaseRadius * 0.66f);
                    Vector3 to = spoke * (BaseRadius * 0.86f);
                    from.y = BaseY;
                    to.y = BaseY;
                    IconBatch.Line(Project(Turn(from, cosYaw, sinYaw), centre, scale),
                                   Project(Turn(to, cosYaw, sinYaw), centre, scale), thin, standEdge);
                }

                for (int i = 0; i < Points.Length; i++)
                {
                    Vector3 view = Turn(Points[i] + raise, cosYaw, sinYaw);
                    viewPoints[i] = view;
                    screenPoints[i] = Project(view, centre, scale);
                }

                int pieces = PieceStyle.Length;
                for (int piece = 0; piece < pieces; piece++)
                {
                    pieceNear[piece] = Turn(PieceMiddle[piece] + raise, cosYaw, sinYaw).z;
                    Vector3 at = Turn(PiecePlanePoint[piece] + raise, cosYaw, sinYaw);
                    Vector3 normal = Turn(PiecePlaneNormal[piece], cosYaw, sinYaw);
                    pieceOver[piece] = Vector3.Dot(normal, Eye - at) > 0f;
                }
                orderCount = 0;
                Visit(0);

                for (int o = 0; o < orderCount; o++)
                {
                    int piece = order[o];
                    int style = PieceStyle[piece];
                    for (int face = PieceFaceStart[piece]; face < PieceFaceStart[piece + 1]; face++)
                    {
                        Vector3 normal = Turn(FaceNormals[face], cosYaw, sinYaw);
                        int first = FaceStart[face];
                        bool shown = Vector3.Dot(normal, Eye - viewPoints[FacePoints[first]]) > 0f;
                        faceShown[face] = shown;
                        if (!shown) continue;

                        int count = FaceStart[face + 1] - first;
                        for (int i = 0; i < count; i++)
                            IconBatch.Points[i] = screenPoints[FacePoints[first + i]];
                        float light = Mathf.Clamp01(Vector3.Dot(normal, Light));
                        IconBatch.Polygon(count, style == Hollow ? hollow
                            : style == Accent ? Color32.Lerp(accentShade, accentLit, light)
                            : Color32.Lerp(bodyShade, bodyLit, light));
                    }

                    // An edge shows when a face beside it does. Where only one
                    // of the two does, it is part of the outline.
                    for (int e = PieceEdgeStart[piece]; e < PieceEdgeStart[piece + 1]; e++)
                    {
                        bool a = faceShown[EdgeFaceA[e]];
                        bool b = faceShown[EdgeFaceB[e]];
                        if (!a && !b) continue;
                        bool rimEdge = a != b;
                        IconBatch.Line(screenPoints[EdgeA[e]], screenPoints[EdgeB[e]],
                                       rimEdge ? wide : thin, rimEdge ? outline : edge);
                    }
                }
            }

            /// <summary>Lists a piece and everything attached to it, from the back to the front.</summary>
            private void Visit(int piece)
            {
                // The far ones first. The lists are short.
                int[] children = PieceChildren[piece];
                for (int i = 1; i < children.Length; i++)
                {
                    int child = children[i];
                    int j = i - 1;
                    while (j >= 0 && pieceNear[children[j]] > pieceNear[child])
                    {
                        children[j + 1] = children[j];
                        j--;
                    }
                    children[j + 1] = child;
                }

                for (int i = 0; i < children.Length; i++)
                    if (!pieceOver[children[i]]) Visit(children[i]);
                order[orderCount++] = piece;
                for (int i = 0; i < children.Length; i++)
                    if (pieceOver[children[i]]) Visit(children[i]);
            }
        }

        /// <summary>Puts a model together out of lofts: two flat rings of points and the faces between them.</summary>
        private sealed class IconBuilder
        {
            private const float FrameHeight = 1.15f;    // the tallest a model may be, in the units it is two wide in
            private const float FrameMiddle = 0.06f;

            /// <summary>Applied to every point given from now on.</summary>
            public Matrix4x4 Frame = Matrix4x4.identity;

            private readonly List<Vector3> points = new List<Vector3>();
            private readonly List<int> faceStart = new List<int>();
            private readonly List<int> facePoints = new List<int>();
            private readonly List<Vector3> faceNormals = new List<Vector3>();
            private readonly List<int> edgeA = new List<int>();
            private readonly List<int> edgeB = new List<int>();
            private readonly List<int> edgeFaceA = new List<int>();
            private readonly List<int> edgeFaceB = new List<int>();
            private readonly List<int> pieceFaceStart = new List<int>();
            private readonly List<int> pieceEdgeStart = new List<int>();
            private readonly List<int> pieceStyle = new List<int>();
            private readonly List<int> pieceParent = new List<int>();
            private readonly List<Vector3> pieceMiddle = new List<Vector3>();
            private readonly List<Vector3> piecePlanePoint = new List<Vector3>();
            private readonly List<Vector3> piecePlaneNormal = new List<Vector3>();
            private readonly Dictionary<int, int> edgeLookup = new Dictionary<int, int>();

            /// <summary>Four corners around a middle, spanned by two directions.</summary>
            public static Vector3[] Rect(Vector3 middle, Vector3 u, Vector3 v, float halfU, float halfV)
            {
                return new[]
                {
                    middle - u * halfU - v * halfV, middle + u * halfU - v * halfV,
                    middle + u * halfU + v * halfV, middle - u * halfU + v * halfV
                };
            }

            /// <summary>Eight corners around the X axis, flat on top and underneath.</summary>
            public static Vector3[] Ring(float x, float radiusY, float radiusZ)
            {
                const int sides = 8;
                Vector3[] ring = new Vector3[sides];
                for (int i = 0; i < sides; i++)
                {
                    float angle = (i + 0.5f) * (2f * Mathf.PI / sides);
                    ring[i] = new Vector3(x, Mathf.Sin(angle) * radiusY, Mathf.Cos(angle) * radiusZ);
                }
                return ring;
            }

            /// <summary>A box, grown along an axis from the face that touches the piece it is attached to.</summary>
            public int Box(int parent, int style, Vector3 min, Vector3 max, Vector3 grow)
            {
                Vector3 middle = (min + max) * 0.5f;
                Vector3 half = (max - min) * 0.5f;
                Vector3 u;
                Vector3 v;
                float halfU;
                float halfV;
                float reach;
                if (Mathf.Abs(grow.x) > 0.5f)
                {
                    u = Vector3.up; v = Vector3.forward; halfU = half.y; halfV = half.z; reach = half.x;
                }
                else if (Mathf.Abs(grow.y) > 0.5f)
                {
                    u = Vector3.right; v = Vector3.forward; halfU = half.x; halfV = half.z; reach = half.y;
                }
                else
                {
                    u = Vector3.right; v = Vector3.up; halfU = half.x; halfV = half.y; reach = half.z;
                }
                Vector3 step = grow.normalized * reach;
                return Loft(parent, style, Rect(middle - step, u, v, halfU, halfV),
                            Rect(middle + step, u, v, halfU, halfV));
            }

            /// <summary>A piece between two rings. It is attached where the first ring is and grows towards the second.</summary>
            public int Loft(int parent, int style, Vector3[] from, Vector3[] to)
            {
                Vector3 start = Middle(from);
                return Loft(parent, style, from, to, start, Middle(to) - start);
            }

            /// <summary>
            /// A piece between two rings, attached across a plane of its own:
            /// the piece lies on the side the normal points to, the piece it
            /// is attached to on the other.
            /// </summary>
            public int Loft(int parent, int style, Vector3[] from, Vector3[] to,
                            Vector3 planePoint, Vector3 planeNormal)
            {
                int count = from.Length;
                int first = points.Count;
                Vector3 middle = Vector3.zero;
                for (int i = 0; i < count * 2; i++)
                {
                    Vector3 point = Frame.MultiplyPoint3x4(i < count ? from[i] : to[i - count]);
                    points.Add(point);
                    middle += point;
                }
                middle /= count * 2;

                int piece = pieceStyle.Count;
                pieceStyle.Add(style);
                pieceParent.Add(parent);
                pieceMiddle.Add(middle);
                piecePlanePoint.Add(Frame.MultiplyPoint3x4(planePoint));
                piecePlaneNormal.Add(Frame.MultiplyVector(planeNormal).normalized);
                pieceFaceStart.Add(faceNormals.Count);
                pieceEdgeStart.Add(edgeA.Count);
                edgeLookup.Clear();

                int[] cap = new int[count];
                for (int i = 0; i < count; i++) cap[i] = first + i;
                AddFace(middle, cap);
                for (int i = 0; i < count; i++) cap[i] = first + count + i;
                AddFace(middle, cap);
                for (int i = 0; i < count; i++)
                {
                    int next = (i + 1) % count;
                    AddFace(middle, first + i, first + next, first + count + next, first + count + i);
                }
                return piece;
            }

            private static Vector3 Middle(Vector3[] ring)
            {
                Vector3 sum = Vector3.zero;
                foreach (Vector3 point in ring) sum += point;
                return sum / ring.Length;
            }

            private void AddFace(Vector3 inside, params int[] corners)
            {
                // Newell's sum gives the normal of a flat polygon whatever its shape.
                Vector3 normal = Vector3.zero;
                for (int i = 0; i < corners.Length; i++)
                {
                    Vector3 a = points[corners[i]];
                    Vector3 b = points[corners[(i + 1) % corners.Length]];
                    normal.x += (a.y - b.y) * (a.z + b.z);
                    normal.y += (a.z - b.z) * (a.x + b.x);
                    normal.z += (a.x - b.x) * (a.y + b.y);
                }
                normal.Normalize();
                if (Vector3.Dot(normal, points[corners[0]] - inside) < 0f) normal = -normal;

                int face = faceNormals.Count;
                faceNormals.Add(normal);
                faceStart.Add(facePoints.Count);
                facePoints.AddRange(corners);

                // Two faces of a piece meet in every edge of it.
                for (int i = 0; i < corners.Length; i++)
                {
                    int a = corners[i];
                    int b = corners[(i + 1) % corners.Length];
                    int key = Mathf.Min(a, b) * 4096 + Mathf.Max(a, b);
                    if (edgeLookup.TryGetValue(key, out int edge))
                    {
                        edgeFaceB[edge] = face;
                    }
                    else
                    {
                        edgeLookup[key] = edgeA.Count;
                        edgeA.Add(a);
                        edgeB.Add(b);
                        edgeFaceA.Add(face);
                        edgeFaceB.Add(face);
                    }
                }
            }

            /// <summary>
            /// The finished model, moved onto the axis it turns about and
            /// sized to fill the frame it is drawn in.
            /// </summary>
            public IconModel Build(float restYaw)
            {
                Vector3 min = points[0];
                Vector3 max = points[0];
                foreach (Vector3 point in points)
                {
                    min = Vector3.Min(min, point);
                    max = Vector3.Max(max, point);
                }
                Vector3 shift = -(min + max) * 0.5f;
                float radius = 0f;
                foreach (Vector3 point in points)
                {
                    float x = point.x + shift.x;
                    float z = point.z + shift.z;
                    radius = Mathf.Max(radius, Mathf.Sqrt(x * x + z * z));
                }
                float scale = Mathf.Min(1f / radius, FrameHeight / (max.y - min.y));
                Vector3 lift = new Vector3(0f, FrameMiddle, 0f);

                int pieces = pieceStyle.Count;
                IconModel model = new IconModel
                {
                    RestYaw = Mathf.Repeat(restYaw, 360f),
                    Points = new Vector3[points.Count],
                    FacePoints = facePoints.ToArray(),
                    FaceNormals = faceNormals.ToArray(),
                    EdgeA = edgeA.ToArray(),
                    EdgeB = edgeB.ToArray(),
                    EdgeFaceA = edgeFaceA.ToArray(),
                    EdgeFaceB = edgeFaceB.ToArray(),
                    PieceStyle = pieceStyle.ToArray(),
                    PieceMiddle = new Vector3[pieces],
                    PiecePlanePoint = new Vector3[pieces],
                    PiecePlaneNormal = piecePlaneNormal.ToArray(),
                    PieceChildren = new int[pieces][],
                    BaseRadius = 0.9f
                };
                for (int i = 0; i < points.Count; i++)
                    model.Points[i] = (points[i] + shift) * scale + lift;
                for (int i = 0; i < pieces; i++)
                {
                    model.PieceMiddle[i] = (pieceMiddle[i] + shift) * scale + lift;
                    model.PiecePlanePoint[i] = (piecePlanePoint[i] + shift) * scale + lift;
                }

                // One more entry at the end of each list closes its last range.
                faceStart.Add(facePoints.Count);
                pieceFaceStart.Add(faceNormals.Count);
                pieceEdgeStart.Add(edgeA.Count);
                model.FaceStart = faceStart.ToArray();
                model.PieceFaceStart = pieceFaceStart.ToArray();
                model.PieceEdgeStart = pieceEdgeStart.ToArray();

                List<int> children = new List<int>();
                for (int piece = 0; piece < pieces; piece++)
                {
                    children.Clear();
                    for (int other = 0; other < pieces; other++)
                        if (pieceParent[other] == piece) children.Add(other);
                    model.PieceChildren[piece] = children.ToArray();
                }

                // The stand is under the lowest point, but never close under a
                // flat model: that one floats.
                float lowest = (min.y + shift.y) * scale + FrameMiddle;
                model.BaseY = Mathf.Min(lowest - 0.1f, -0.42f);
                model.Reserve();
                return model;
            }
        }

        /// <summary>
        /// The items. In every one +X is its length, +Y is up, and a
        /// piece is attached to the one before it, so that the painting order
        /// follows from how the thing is put together.
        /// </summary>
        private static class IconModels
        {
            private const int Body = IconModel.Body;
            private const int Accent = IconModel.Accent;
            private const int Hollow = IconModel.Hollow;
            private static readonly Vector3 X = Vector3.right;
            private static readonly Vector3 Y = Vector3.up;
            private static readonly Vector3 Z = Vector3.forward;

            private static IconModel[] models;

            /// <summary>The model of an upgrade, in the order of NeonUpgrade.</summary>
            public static IconModel Get(int upgrade)
            {
                if (models == null)
                    models = new[] { Bag(), Scanner(), Reach(), Silencer(), Ladder() };
                return models[Mathf.Clamp(upgrade, 0, models.Length - 1)];
            }

            private static Vector3 P(float x, float y, float z)
            {
                return new Vector3(x, y, z);
            }

            /// <summary>A holdall: a round body, a pocket, a zip along the top and two handles.</summary>
            private static IconModel Bag()
            {
                IconBuilder b = new IconBuilder();
                const float top = 0.3696f;      // of the flat top of the body
                const float side = 0.425f;      // of its flat side

                int body = b.Loft(-1, Body, IconBuilder.Ring(-0.8f, 0.4f, 0.46f), IconBuilder.Ring(0.8f, 0.4f, 0.46f));
                // The ends draw in to a panel.
                b.Loft(body, Body, IconBuilder.Ring(0.8f, 0.4f, 0.46f), IconBuilder.Ring(0.96f, 0.25f, 0.29f));
                b.Loft(body, Body, IconBuilder.Ring(-0.8f, 0.4f, 0.46f), IconBuilder.Ring(-0.96f, 0.25f, 0.29f));

                int zip = b.Box(body, Accent, P(-0.62f, top, -0.03f), P(0.62f, top + 0.03f, 0.03f), Y);

                int pocket = b.Box(body, Body, P(-0.46f, -0.13f, side), P(0.46f, 0.11f, side + 0.08f), Z);
                b.Box(pocket, Accent, P(-0.34f, 0.03f, side + 0.08f), P(0.34f, 0.06f, side + 0.095f), Z);

                // A handle is a post, the bar on it, and a second post that
                // hangs from the bar. The two handles stand either side of
                // the zip, so which of them is in front of it depends on the
                // side the viewer is on.
                for (int i = 0; i < 2; i++)
                {
                    float sign = i == 0 ? 1f : -1f;
                    float z = 0.11f * sign;
                    int post = b.Loft(zip, Body,
                        IconBuilder.Rect(P(-0.365f, top, z), X, Z, 0.035f, 0.025f),
                        IconBuilder.Rect(P(-0.365f, 0.66f, z), X, Z, 0.035f, 0.025f),
                        P(0f, top, 0.06f * sign), Z * sign);
                    int bar = b.Box(post, Body, P(-0.4f, 0.66f, z - 0.025f), P(0.4f, 0.73f, z + 0.025f), Y);
                    b.Box(bar, Body, P(0.33f, top, z - 0.025f), P(0.4f, 0.66f, z + 0.025f), -Y);
                }
                return b.Build(-32f);
            }

            /// <summary>The tool itself: receiver, cells, grip, and the prongs a brick is drawn in between.</summary>
            private static IconModel Scanner()
            {
                IconBuilder b = new IconBuilder();
                int receiver = b.Box(-1, Body, P(-0.85f, -0.17f, -0.19f), P(-0.05f, 0.17f, 0.19f), X);
                int shroud = b.Box(receiver, Body, P(-0.05f, -0.13f, -0.14f), P(0.56f, 0.13f, 0.14f), X);
                int collar = b.Box(shroud, Body, P(0.56f, -0.165f, -0.18f), P(0.63f, 0.165f, 0.18f), X);
                b.Box(collar, Body, P(0.63f, -0.21f, 0.105f), P(1f, 0.21f, 0.2f), X);
                b.Box(collar, Body, P(0.63f, -0.21f, -0.2f), P(1f, 0.21f, -0.105f), X);
                b.Box(collar, Accent, P(0.72f, -0.06f, -0.06f), P(0.84f, 0.06f, 0.06f), X);

                // The grip leans back, and hangs under the receiver.
                Vector3 hand = P(-0.58f, -0.17f, 0f);
                b.Loft(receiver, Body, IconBuilder.Rect(hand, X, Z, 0.13f, 0.08f),
                       IconBuilder.Rect(P(-0.72f, -0.62f, 0f), X, Z, 0.12f, 0.08f), hand, -Y);

                // Cells along the top, a conduit to the prongs, fins on the side.
                for (int i = 0; i < 4; i++)
                {
                    float x = -0.79f + 0.18f * i;
                    b.Box(receiver, Accent, P(x, 0.17f, -0.1f), P(x + 0.13f, 0.245f, 0.1f), Y);
                }
                b.Box(shroud, Accent, P(0f, 0.13f, -0.04f), P(0.52f, 0.16f, 0.04f), Y);
                for (int i = 0; i < 3; i++)
                {
                    float x = 0.06f + 0.15f * i;
                    b.Box(shroud, Body, P(x, -0.09f, 0.14f), P(x + 0.07f, 0.09f, 0.175f), Z);
                    b.Box(shroud, Body, P(x, -0.09f, -0.175f), P(x + 0.07f, 0.09f, -0.14f), -Z);
                }
                return b.Build(-32f);
            }

            /// <summary>An arm in three sections, each thinner than the last, with a claw at the end.</summary>
            private static IconModel Reach()
            {
                IconBuilder b = new IconBuilder();
                b.Frame = Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, 27f));

                int piece = b.Box(-1, Body, P(-1f, -0.2f, -0.2f), P(-0.68f, 0.2f, 0.2f), X);
                piece = b.Box(piece, Accent, P(-0.68f, -0.25f, -0.25f), P(-0.61f, 0.25f, 0.25f), X);
                piece = b.Box(piece, Body, P(-0.61f, -0.17f, -0.17f), P(-0.12f, 0.17f, 0.17f), X);
                piece = b.Box(piece, Accent, P(-0.12f, -0.205f, -0.205f), P(-0.05f, 0.205f, 0.205f), X);
                piece = b.Box(piece, Body, P(-0.05f, -0.125f, -0.125f), P(0.4f, 0.125f, 0.125f), X);
                piece = b.Box(piece, Accent, P(0.4f, -0.16f, -0.16f), P(0.46f, 0.16f, 0.16f), X);
                piece = b.Box(piece, Body, P(0.46f, -0.08f, -0.08f), P(0.8f, 0.08f, 0.08f), X);
                int palm = b.Box(piece, Body, P(0.8f, -0.2f, -0.1f), P(0.88f, 0.2f, 0.1f), X);

                // Two fingers that open, and bend in again at the tips.
                for (int i = 0; i < 2; i++)
                {
                    float sign = i == 0 ? 1f : -1f;
                    Vector3 root = P(0.88f, 0.14f * sign, 0f);
                    Vector3 knuckle = P(1.12f, 0.27f * sign, 0f);
                    int finger = b.Loft(palm, Body,
                        IconBuilder.Rect(root, Y, Z, 0.055f, 0.085f),
                        IconBuilder.Rect(knuckle, Y, Z, 0.05f, 0.075f), root, X);
                    b.Loft(finger, Accent,
                        IconBuilder.Rect(knuckle, Y, Z, 0.05f, 0.075f),
                        IconBuilder.Rect(P(1.3f, 0.17f * sign, 0f), Y, Z, 0.035f, 0.06f), knuckle, X);
                }
                return b.Build(-34f);
            }

            /// <summary>A silencer: a ribbed tube with a thread at one end and the bore at the other.</summary>
            private static IconModel Silencer()
            {
                IconBuilder b = new IconBuilder();
                const float tube = 0.23f;
                const float rib = 0.275f;

                int middle = b.Loft(-1, Body, IconBuilder.Ring(-0.05f, tube, tube), IconBuilder.Ring(0.4f, tube, tube));

                // Towards the muzzle.
                int piece = b.Loft(middle, Accent, IconBuilder.Ring(0.4f, rib, rib), IconBuilder.Ring(0.5f, rib, rib));
                piece = b.Loft(piece, Body, IconBuilder.Ring(0.5f, tube, tube), IconBuilder.Ring(0.84f, tube, tube));
                piece = b.Loft(piece, Body, IconBuilder.Ring(0.84f, rib, rib), IconBuilder.Ring(0.96f, rib, rib));
                piece = b.Loft(piece, Accent, IconBuilder.Ring(0.96f, 0.13f, 0.13f), IconBuilder.Ring(0.972f, 0.13f, 0.13f));
                b.Loft(piece, Hollow, IconBuilder.Ring(0.972f, 0.08f, 0.08f), IconBuilder.Ring(0.98f, 0.08f, 0.08f));

                // Towards the thread.
                piece = b.Loft(middle, Accent, IconBuilder.Ring(-0.05f, rib, rib), IconBuilder.Ring(-0.15f, rib, rib));
                piece = b.Loft(piece, Body, IconBuilder.Ring(-0.15f, tube, tube), IconBuilder.Ring(-0.52f, tube, tube));
                piece = b.Loft(piece, Body, IconBuilder.Ring(-0.52f, rib, rib), IconBuilder.Ring(-0.68f, rib, rib));
                b.Loft(piece, Accent, IconBuilder.Ring(-0.68f, 0.13f, 0.13f), IconBuilder.Ring(-0.98f, 0.13f, 0.13f));
                return b.Build(-30f);
            }

            /// <summary>A ladder, leaning as it would against a wall: two rails, the rungs between them, lit ends.</summary>
            private static IconModel Ladder()
            {
                IconBuilder b = new IconBuilder();
                b.Frame = Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, 60f));
                const float gap = 0.4f;         // from the middle of the ladder to the middle of a rail
                const float rail = 0.06f;       // half the thickness of a rail
                const float inner = gap - rail;
                const float end = 0.92f;

                // The second rail and the rungs are both attached across the
                // inner face of that rail. Seen from either side that puts the
                // rungs between the two rails.
                int near = b.Box(-1, Body, P(-end, -rail, gap - rail), P(end, rail, gap + rail), X);
                int far = b.Loft(near, Body,
                    IconBuilder.Rect(P(-end, 0f, -gap), Y, Z, rail, rail),
                    IconBuilder.Rect(P(end, 0f, -gap), Y, Z, rail, rail),
                    P(0f, 0f, -inner), -Z);
                for (int i = 0; i < 5; i++)
                {
                    float x = -0.64f + 0.32f * i;
                    b.Loft(far, Body,
                        IconBuilder.Rect(P(x, 0f, -inner), X, Y, 0.045f, 0.04f),
                        IconBuilder.Rect(P(x, 0f, inner), X, Y, 0.045f, 0.04f),
                        P(0f, 0f, -inner), Z);
                }

                // Lamps on the top ends, and feet.
                foreach (int piece in new[] { near, far })
                {
                    float z = piece == near ? gap : -gap;
                    b.Box(piece, Accent, P(end, -rail - 0.015f, z - rail - 0.015f),
                          P(end + 0.08f, rail + 0.015f, z + rail + 0.015f), X);
                    b.Box(piece, Accent, P(-end - 0.06f, -rail - 0.02f, z - rail - 0.02f),
                          P(-end, rail + 0.02f, z + rail + 0.02f), -X);
                }
                return b.Build(58f);
            }
        }

        /// <summary>
        /// Collects the faces and lines of one picture and hands them to the
        /// panel as a single mesh. Every shape gets the same one-pixel
        /// coverage ramp at its edges as the other drawn elements have.
        /// </summary>
        private static class IconBatch
        {
            private const int MaxVertices = 8192;
            private const int MaxIndices = 32768;

            /// <summary>The corners of the next polygon, in panel units.</summary>
            public static readonly Vector2[] Points = new Vector2[Shapes.MaxPoints];

            private static readonly Vector2[] Inner = new Vector2[Shapes.MaxPoints];
            private static readonly Vector2[] Outer = new Vector2[Shapes.MaxPoints];
            private static readonly Vertex[] Vertices = new Vertex[MaxVertices];
            private static readonly ushort[] Indices = new ushort[MaxIndices];
            private static int vertexCount;
            private static int indexCount;
            private static float half;      // half a device pixel, in panel units

            public static void Begin(float pixels)
            {
                vertexCount = 0;
                indexCount = 0;
                half = 0.5f / pixels;
            }

            /// <summary>Fills the convex polygon in Points. Its corners may run either way round.</summary>
            public static void Polygon(int count, Color32 color)
            {
                if (count < 3 || color.a == 0) return;

                // Twice the area, positive when the corners run clockwise on
                // a screen with Y pointing down.
                float area = 0f;
                float around = 0f;
                for (int i = 0; i < count; i++)
                {
                    Vector2 a = Points[i];
                    Vector2 b = Points[(i + 1) % count];
                    area += a.x * b.y - b.x * a.y;
                    around += (b - a).magnitude;
                }
                if (area < 0f)
                {
                    System.Array.Reverse(Points, 0, count);
                    area = -area;
                }

                // A face seen almost from its edge is thinner than a pixel.
                // The lines along it cover it; a fill would only fold over.
                if (around <= 0f || area / around < half * 1.5f) return;
                Write(count, color);
            }

            /// <summary>A straight line of a width, with square ends that close the corners of an outline.</summary>
            public static void Line(Vector2 a, Vector2 b, float width, Color32 color)
            {
                Vector2 along = b - a;
                float length = along.magnitude;
                if (length < 0.0001f || color.a == 0) return;
                along /= length;
                Vector2 cap = along * (width * 0.5f);
                Vector2 across = new Vector2(-along.y, along.x) * (width * 0.5f);
                Points[0] = a - cap - across;
                Points[1] = b + cap - across;
                Points[2] = b + cap + across;
                Points[3] = a - cap + across;
                Write(4, color);
            }

            /// <summary>Appends the clockwise polygon in Points: its inside solid, and a ramp to nothing around it.</summary>
            private static void Write(int count, Color32 color)
            {
                if (vertexCount + count * 2 > MaxVertices ||
                    indexCount + (count - 2) * 3 + count * 6 > MaxIndices)
                {
                    return;
                }
                Shapes.Inset(Points, count, half, Inner);
                Shapes.Inset(Points, count, -half, Outer);

                Color32 clear = new Color32(color.r, color.g, color.b, 0);
                int inner = vertexCount;
                int outer = inner + count;
                for (int i = 0; i < count; i++)
                {
                    Vertices[vertexCount++] = new Vertex
                    {
                        position = new Vector3(Inner[i].x, Inner[i].y, Vertex.nearZ), tint = color
                    };
                }
                for (int i = 0; i < count; i++)
                {
                    Vertices[vertexCount++] = new Vertex
                    {
                        position = new Vector3(Outer[i].x, Outer[i].y, Vertex.nearZ), tint = clear
                    };
                }

                for (int i = 1; i < count - 1; i++)
                {
                    Indices[indexCount++] = (ushort)inner;
                    Indices[indexCount++] = (ushort)(inner + i);
                    Indices[indexCount++] = (ushort)(inner + i + 1);
                }
                for (int i = 0; i < count; i++)
                {
                    int next = (i + 1) % count;
                    Indices[indexCount++] = (ushort)(outer + i);
                    Indices[indexCount++] = (ushort)(outer + next);
                    Indices[indexCount++] = (ushort)(inner + next);
                    Indices[indexCount++] = (ushort)(outer + i);
                    Indices[indexCount++] = (ushort)(inner + next);
                    Indices[indexCount++] = (ushort)(inner + i);
                }
            }

            /// <summary>Hands everything collected since Begin to the panel.</summary>
            public static void Flush(MeshGenerationContext context)
            {
                if (indexCount == 0) return;
                MeshWriteData mesh = context.Allocate(vertexCount, indexCount);
                for (int i = 0; i < vertexCount; i++)
                    mesh.SetNextVertex(Vertices[i]);
                for (int i = 0; i < indexCount; i++)
                    mesh.SetNextIndex(Indices[i]);
            }
        }
    }
}
