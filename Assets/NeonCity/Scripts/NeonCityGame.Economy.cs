using System.Collections.Generic;
using UnityEngine;

namespace NeonCity
{
    // The bag and the kiosks. Every brick taken goes into a bag of limited
    // size. Kiosks stand deep in the alleys and buy what is in it. A bust
    // costs the bag, so what counts is what has been sold.
    public sealed partial class NeonCityGame
    {
        private const float KioskReach = 3.5f;
        private const float KioskDrawDistance = 85f;
        private const float KioskLightDistance = 45f;

        private const int KioskOpenLook = 0;
        private const int KioskLitLook = 1;
        private const int KioskClosedLook = 2;

        // The awning, in the kiosk's own space: how high it is hinged, how
        // far behind the front, how far it comes out and how it hangs.
        private const float KioskAwningHeight = 2.3f;
        private const float KioskAwningInset = 0.05f;
        private const float KioskAwningReach = 0.6f;
        private const float KioskAwningTilt = 18f;
        private const float KioskHeadClearance = 0.2f;  // kept between the view and the awning

        // Out from the middle of the kiosk to the awning's edge, and how low
        // that edge hangs.
        private static readonly float KioskAwningOut =
            0.5f * NeonCityWorld.KioskDepth - KioskAwningInset +
            KioskAwningReach * Mathf.Cos(KioskAwningTilt * Mathf.Deg2Rad);
        private static readonly float KioskAwningLow =
            KioskAwningHeight - 0.02f - KioskAwningReach * Mathf.Sin(KioskAwningTilt * Mathf.Deg2Rad);

        // A sale shows on the kiosk that made it.
        private const float KioskCheerTime = 0.7f;      // its lights swell and fade, the vendor waves
        private const float KioskHopTime = 0.26f;       // a brick on its counter, up and down
        private const float KioskHopGap = 0.08f;        // from one brick to the next
        private const float KioskHopHeight = 0.09f;

        private const float KioskShutterTime = 0.35f;   // the shutter, down or up
        private const float KioskSill = 1.06f;          // the top of the counter
        private const float KioskLintel = 2.1f;         // the top of the window over it
        private const float KioskBeaconEvery = 1.6f;    // seconds from one blink of the mast to the next
        private const float KioskBeaconOn = 0.35f;

        // Where the vendor stands in the booth, and how near a customer in
        // front of it has to be for the vendor to look at them.
        // The booth is seen from its front, so its +X is on the customer's left.
        private static readonly Vector3 VendorSpot = new Vector3(0.34f, 0f, -0.14f);
        // The arm that waves is the one toward the middle of the booth.
        private static readonly Vector3 VendorShoulder = new Vector3(-ShoulderOffset, ShoulderHeight, 0f);
        private const float VendorNotice = 9f;

        private static readonly Color KioskOrange = new Color(1f, 0.3f, 0.04f);
        private static readonly Vector4 KioskPaint = new Vector4(0.045f, 0.032f, 0.022f, 0.4f);
        private static readonly Vector4 KioskDark = new Vector4(0.012f, 0.011f, 0.010f, 0.3f);
        private static readonly Vector4 KioskGlass = new Vector4(0.02f, 0.016f, 0.012f, 0.9f);
        private static readonly Color KioskGold = new Color(1f, 0.81f, 0.044f);
        private static readonly Vector4 VendorCoat = new Vector4(0.095f, 0.060f, 0.040f, 0.45f);
        private static readonly Vector4 VendorApron = new Vector4(0.150f, 0.115f, 0.080f, 0.3f);
        private static readonly Vector4 VendorTrousers = new Vector4(0.050f, 0.035f, 0.028f, 0.35f);
        private static readonly Vector4 VendorHat = new Vector4(0.170f, 0.135f, 0.070f, 0.25f);
        private static readonly Vector4 VendorSkin = new Vector4(0.075f, 0.075f, 0.085f, 0.4f);

        /// <summary>A lit part of a kiosk: the colour it glows in, and how brightly.</summary>
        private struct KioskGlow
        {
            public Renderer Part;
            public int Hue;         // a palette colour, or one of the hues below
            public float Lines;
            public float Fill;
            public float Shut;      // its fill while the kiosk is closed
        }

        private const int KioskHueOwn = -1;         // the kiosk's orange; red while it is closed
        private const int KioskHueCredits = -2;
        private const int KioskHueWhite = -3;

        private sealed class KioskModel
        {
            public Transform Root;
            public Renderer[] Shell;
            public KioskGlow[] Glows;
            public Renderer[] Slats;
            public Renderer[] Wares;
            public Vector3[] WareRest;
            public Renderer[] Stock;
            public Renderer[] Vendor;
            public Renderer Visor;
            public Renderer Beacon;
            public Transform Inside;
            public Transform Shutter;
            public Transform Upper;
            public Transform Neck;
            public Transform Arm;
            public float Shut = -1f;        // 0 open .. 1 shut, and negative until it is first set
            public float HeadYaw;
            public bool BeaconLit;
            public bool Shown = true;
            public bool Lively;
            public int Look = -1;
        }

        // The shell in the order it is built: cabinet, floor, back, two sides,
        // counter, roof, shutter box, awning, valance, vent, mast and two
        // shelves. Line brightness of each while nobody aims at it, and
        // whether it is the darker of the two paints.
        private static readonly float[] KioskLines =
            { 0.4f, 0f, 0.2f, 0.4f, 0.4f, 0.55f, 0.45f, 0.4f, 0.55f, 0.5f, 0.3f, 0.5f, 0.45f, 0.45f };
        private static readonly bool[] KioskSteel =
            { false, true, false, false, false, true, true, true, true, true, false, true, true, true };

        // The bricks on the counter and on the shelves: which palette hue
        // each one shows. The first three of the counter are also on the sign.
        private static readonly int[] KioskWareHues = { 0, 3, 5, 1 };
        private static readonly int[] KioskStockHues = { 2, 4, 0, 5, 1, 3, 2, 0 };

        // The vendor's parts in the order they are built: torso, apron, legs,
        // two arms, head, and the brim and crown of the hat.
        private static readonly Vector4[] VendorBodies =
        {
            VendorCoat, VendorApron, VendorTrousers, VendorCoat, VendorCoat,
            VendorSkin, VendorHat, VendorHat
        };

        private readonly int[] bagByColor = new int[6];
        private readonly int[] soldByColor = new int[6];
        private int bagCount;
        private int bagWorth;
        private int credits;

        private KioskModel[] kioskModels;
        private Transform kioskGroup;
        private float kioskTimer;
        private int targetKiosk = -1;
        private int saleKiosk = -1;
        private PaletteMode kioskPalette;

        // ---- Read-only state for the HUD ---------------------------------

        public int BagCount => bagCount;
        public bool BagFull => bagCount >= BagCapacity;

        /// <summary>Credits a kiosk would pay for the bag as it is.</summary>
        public int BagWorth => bagWorth;
        public IReadOnlyList<int> BagByColor => bagByColor;
        public int Credits => credits;

        /// <summary>A kiosk is under the crosshair, close enough to trade with.</summary>
        public bool AimingAtKiosk => targetKiosk >= 0;

        /// <summary>The vendors pull their shutters down while a patrol is out.</summary>
        public bool KioskOpen => !hunted;

        /// <summary>Time.time of the most recent sale, or a large negative number.</summary>
        public float LastSaleTime { get; private set; } = -1000f;
        public int LastSaleCredits { get; private set; }

        /// <summary>Bricks that sale handed over, and how many of each colour.</summary>
        public int LastSaleCount { get; private set; }
        public IReadOnlyList<int> LastSaleByColor => soldByColor;

        /// <summary>Time.time of the last take the full bag refused.</summary>
        public float LastRefusalTime { get; private set; } = -1000f;

        /// <summary>Bricks the last bust cost.</summary>
        public int LastBustLoss { get; private set; }

        /// <summary>Credits for one brick of a colour taken at a height above the street.</summary>
        public int BrickValue(int colorIndex, float height)
        {
            int[] values = config.BrickValues;
            int value = values != null && values.Length > 0
                ? Mathf.Max(0, values[Mathf.Clamp(colorIndex, 0, values.Length - 1)])
                : 1;
            return value * PayFactor(height);
        }

        /// <summary>
        /// How many times its street value the brick under the crosshair
        /// pays: 1 down in the street, and 1 without a brick there.
        /// </summary>
        public int TargetPayFactor => targetPart != null
            ? PayFactor(targetPart.Bricks[targetIndex].MinAndColor.y)
            : 1;

        /// <summary>A brick pays its value once, and once more for every full height band under it.</summary>
        private int PayFactor(float height)
        {
            return config.HeightBand > 0f
                ? 1 + Mathf.FloorToInt(Mathf.Max(0f, height) / config.HeightBand)
                : 1;
        }

        // ---- The bag -----------------------------------------------------

        private void StowBrick(int colorIndex, float height)
        {
            bagByColor[Mathf.Clamp(colorIndex, 0, bagByColor.Length - 1)]++;
            bagCount++;
            bagWorth += BrickValue(colorIndex, height);
        }

        private void EmptyBag()
        {
            System.Array.Clear(bagByColor, 0, bagByColor.Length);
            bagCount = 0;
            bagWorth = 0;
        }

        private void SellBag()
        {
            if (!KioskOpen || bagCount == 0) return;

            credits += bagWorth;
            LastSaleCredits = bagWorth;
            LastSaleCount = bagCount;
            System.Array.Copy(bagByColor, soldByColor, bagByColor.Length);
            LastSaleTime = Time.time;
            saleKiosk = targetKiosk;
            EmptyBag();
            SaveGame();
        }

        /// <summary>The patrol keeps whatever was not sold in time.</summary>
        private void LoseBag()
        {
            LastBustLoss = config.BustTakesBag ? bagCount : 0;
            if (config.BustTakesBag) EmptyBag();
        }

        // ---- Kiosks ------------------------------------------------------
        // The world decides where they stand and keeps people from walking
        // through them. Here they get a body, a vendor and their lights.

        private void CreateKiosks()
        {
            kioskModels = new KioskModel[world.Kiosks.Count];
            kioskGroup = new GameObject("Kiosks").transform;
            kioskGroup.SetParent(transform, false);
            kioskPalette = config.Palette;
        }

        /// <summary>
        /// A booth. A cabinet carries the counter, and over that a window
        /// shows the vendor in front of the shelves. On the roof a sign says
        /// what is traded here, bricks for credits, to anyone who looks down
        /// the alley. All of it stays inside the footprint the world keeps
        /// clear, except overhead.
        /// </summary>
        private KioskModel CreateKioskModel(NeonKiosk kiosk)
        {
            // Local +Z points out from the wall; the counter runs along X.
            Transform root = new GameObject("Kiosk").transform;
            root.SetParent(kioskGroup, false);
            root.SetPositionAndRotation(
                new Vector3(kiosk.Center.x, 0f, kiosk.Center.y),
                Quaternion.LookRotation(new Vector3(kiosk.Facing.x, 0f, kiosk.Facing.y), Vector3.up));

            float length = NeonCityWorld.KioskLength;
            float front = NeonCityWorld.KioskDepth * 0.5f;
            float face = front - 0.08f;         // the booth's front, behind the lip of the counter
            float inner = length - 0.12f;       // between its side walls
            Transform awning = CreatePivot("Awning", root,
                                           new Vector3(0f, KioskAwningHeight, front - KioskAwningInset));
            awning.localRotation = Quaternion.Euler(KioskAwningTilt, 0f, 0f);
            // Everything behind the shutter, which is not drawn while it is down.
            Transform inside = CreatePivot("Inside", root, Vector3.zero);

            var model = new KioskModel { Root = root, Inside = inside };
            model.Shell = new[]
            {
                CreateBox("Cabinet", root, new Vector3(0f, 0.5f, 0.5f * face),
                          new Vector3(inner, 1f, face), KioskOrange, 0f, 0f, KioskPaint),
                CreateBox("Floor", root, new Vector3(0f, 0.3f, -0.5f * front),
                          new Vector3(inner, 0.6f, front), KioskOrange, 0f, 0f, KioskDark),
                CreateBox("Back", root, new Vector3(0f, 1.45f, -front + 0.03f),
                          new Vector3(inner, 1.7f, 0.06f), KioskOrange, 0f, 0f, KioskPaint),
                CreateBox("Side L", root, new Vector3(-0.5f * length + 0.03f, 1.15f, 0.5f * (face - front)),
                          new Vector3(0.06f, 2.3f, face + front), KioskOrange, 0f, 0f, KioskPaint),
                CreateBox("Side R", root, new Vector3(0.5f * length - 0.03f, 1.15f, 0.5f * (face - front)),
                          new Vector3(0.06f, 2.3f, face + front), KioskOrange, 0f, 0f, KioskPaint),
                CreateBox("Counter", root, new Vector3(0f, KioskSill - 0.03f, 0.24f),
                          new Vector3(length + 0.08f, 0.06f, 0.52f), KioskOrange, 0f, 0f, KioskDark),
                CreateBox("Roof", root, new Vector3(0f, 2.36f, 0f),
                          new Vector3(length + 0.08f, 0.12f, 1f), KioskOrange, 0f, 0f, KioskDark),
                CreateBox("Shutter Box", root, new Vector3(0f, 2.2f, face - 0.06f),
                          new Vector3(inner, 0.2f, 0.12f), KioskOrange, 0f, 0f, KioskDark),
                CreateBox("Awning", awning, new Vector3(0f, 0f, 0.5f * KioskAwningReach),
                          new Vector3(length + 0.08f, 0.04f, KioskAwningReach),
                          KioskOrange, 0f, 0f, KioskDark),
                // Short enough to stay above the head of whoever hops under it.
                CreateBox("Valance", awning, new Vector3(0f, -0.04f, KioskAwningReach - 0.01f),
                          new Vector3(length + 0.08f, 0.06f, 0.02f), KioskOrange, 0f, 0f, KioskDark),
                CreateBox("Vent", root, new Vector3(-0.5f, 2.53f, -0.2f),
                          new Vector3(0.44f, 0.22f, 0.4f), KioskOrange, 0f, 0f, KioskPaint),
                CreateBox("Mast", root, new Vector3(0.76f, 2.8f, -0.4f),
                          new Vector3(0.03f, 0.76f, 0.03f), KioskOrange, 0f, 0f, KioskDark),
                CreateBox("Shelf", inside, new Vector3(-0.36f, 1.3f, -front + 0.14f),
                          new Vector3(0.9f, 0.03f, 0.14f), KioskOrange, 0f, 0f, KioskDark),
                CreateBox("Shelf", inside, new Vector3(-0.36f, 1.72f, -front + 0.14f),
                          new Vector3(0.9f, 0.03f, 0.14f), KioskOrange, 0f, 0f, KioskDark)
            };

            // The shutter: slats hanging from the top of the window. Scaled
            // from there, it rolls down to the counter and back up.
            model.Shutter = CreatePivot("Shutter", root, new Vector3(0f, KioskLintel, face - 0.03f));
            model.Slats = new Renderer[6];
            float slat = (KioskLintel - KioskSill) / model.Slats.Length;
            for (int i = 0; i < model.Slats.Length; i++)
            {
                model.Slats[i] = CreateBox("Slat", model.Shutter, new Vector3(0f, -(i + 0.5f) * slat, 0f),
                                           new Vector3(inner, slat, 0.03f), Red, 0f, 0f, KioskDark);
            }

            // What glows. The back of the booth lights the window from
            // behind, dim enough for the prompt in front of it to be read.
            var glows = new List<KioskGlow>(40)
            {
                KioskLight("Back Light", inside, new Vector3(0f, 1.62f, -front + 0.066f),
                           new Vector3(inner - 0.04f, 1.32f, 0.01f), KioskHueOwn, 0.6f, 0.2f),
                KioskLight("Lamp", inside, new Vector3(0f, 2.27f, 0.05f),
                           new Vector3(0.9f, 0.04f, 0.08f), KioskHueOwn, 0f, 2.4f),
                KioskLight("Counter Light", root, new Vector3(0f, KioskSill - 0.075f, front - 0.02f),
                           new Vector3(inner, 0.02f, 0.02f), KioskHueOwn, 0f, 1.6f),
                // The sign, read from the left: bricks, an arrow, and what they
                // turn into. Closed, it is a red board and nothing else.
                KioskLight("Sign", root, new Vector3(0f, 2.65f, 0.2f),
                           new Vector3(1.5f, 0.44f, 0.06f), KioskHueOwn, 1f, 0.04f, 0.5f),
                KioskLight("Sign Brick", root, new Vector3(0.5f, 2.59f, 0.243f),
                           new Vector3(0.19f, 0.1f, 0.024f), KioskWareHues[0], 1f, 0.8f),
                KioskLight("Sign Brick", root, new Vector3(0.3f, 2.59f, 0.243f),
                           new Vector3(0.19f, 0.1f, 0.024f), KioskWareHues[1], 1f, 0.8f),
                KioskLight("Sign Brick", root, new Vector3(0.4f, 2.7f, 0.243f),
                           new Vector3(0.19f, 0.1f, 0.024f), KioskWareHues[2], 1f, 0.8f),
                KioskLight("Sign Arrow", root, new Vector3(-0.005f, 2.65f, 0.243f),
                           new Vector3(0.21f, 0.035f, 0.024f), KioskHueWhite, 0f, 2.2f),
                KioskLight("Sign Arrow", root, new Vector3(-0.08f, 2.692f, 0.243f),
                           new Vector3(0.13f, 0.035f, 0.024f), KioskHueWhite, 0f, 2.2f, 0f, 40f),
                KioskLight("Sign Arrow", root, new Vector3(-0.08f, 2.608f, 0.243f),
                           new Vector3(0.13f, 0.035f, 0.024f), KioskHueWhite, 0f, 2.2f, 0f, -40f),
                KioskLight("Sign Credit", root, new Vector3(-0.44f, 2.65f, 0.243f),
                           new Vector3(0.19f, 0.19f, 0.024f), KioskHueCredits, 1f, 1f, 0f, 45f),
                // A stack of credits on the counter.
                KioskLight("Credit", root, new Vector3(0.74f, KioskSill + 0.009f, 0.3f),
                           new Vector3(0.1f, 0.016f, 0.1f), KioskHueCredits, 1f, 0.5f),
                KioskLight("Credit", root, new Vector3(0.745f, KioskSill + 0.029f, 0.295f),
                           new Vector3(0.1f, 0.016f, 0.1f), KioskHueCredits, 1f, 0.5f),
                KioskLight("Credit", root, new Vector3(0.738f, KioskSill + 0.049f, 0.303f),
                           new Vector3(0.1f, 0.016f, 0.1f), KioskHueCredits, 1f, 0.5f)
            };
            // A string of bulbs along the roof, one in each colour of brick.
            for (int i = 0; i < 7; i++)
            {
                // No lines: on a part this small they would be all there is,
                // and they would bleach its colour.
                glows.Add(KioskLight("Bulb", root, new Vector3(-0.78f + 0.26f * i, 2.36f, front + 0.035f),
                                     new Vector3(0.07f, 0.07f, 0.07f), i % 6, 0f, 1.15f));
            }
            // What each colour of brick fetches, on the front of the cabinet:
            // the brick, and a bar as long as its price.
            glows.Add(KioskLight("Price Board", root, new Vector3(0f, 0.52f, face + 0.006f),
                                 new Vector3(1.44f, 0.84f, 0.012f), KioskHueOwn, 0.7f, 0.05f));
            int dearest = 1;
            for (int i = 0; i < 6; i++) dearest = Mathf.Max(dearest, BrickValue(i, 0f));
            for (int i = 0; i < 6; i++)
            {
                float height = 0.845f - 0.13f * i;
                float bar = Mathf.Max(0.06f, 0.96f * BrickValue(i, 0f) / dearest);
                glows.Add(KioskLight("Price Brick", root, new Vector3(0.56f, height, face + 0.016f),
                                     new Vector3(0.2f, 0.09f, 0.012f), i, 1f, 0.6f));
                glows.Add(KioskLight("Price Bar", root, new Vector3(0.42f - 0.5f * bar, height, face + 0.016f),
                                     new Vector3(bar, 0.04f, 0.012f), KioskHueCredits, 0f, 0.9f));
            }
            // The stripes of the awning, a little thicker than its cloth so
            // that they show from above and from below.
            for (int i = 0; i < 5; i++)
            {
                glows.Add(KioskLight("Stripe", awning,
                                     new Vector3(-0.72f + 0.36f * i, 0f, 0.5f * KioskAwningReach),
                                     new Vector3(0.18f, 0.05f, KioskAwningReach - 0.02f),
                                     KioskHueOwn, 0f, 0.3f, 0.04f));
            }
            // A poster on either side, for whoever comes along the wall.
            for (int end = 0; end < 2; end++)
            {
                float side = end == 0 ? -1f : 1f;
                float wall = 0.5f * length * side;
                glows.Add(KioskLight("Poster", root, new Vector3(wall + 0.006f * side, 1.56f, -0.04f),
                                     new Vector3(0.012f, 0.74f, 0.5f), KioskHueOwn, 0.7f, 0.14f));
                glows.Add(KioskLight("Poster Brick", root, new Vector3(wall + 0.016f * side, 1.68f, -0.04f),
                                     new Vector3(0.012f, 0.11f, 0.24f), 1 + 3 * end, 1f, 0.7f));
                KioskGlow credit = KioskLight("Poster Credit", root,
                                              new Vector3(wall + 0.016f * side, 1.4f, -0.04f),
                                              new Vector3(0.012f, 0.12f, 0.12f), KioskHueCredits, 1f, 0.9f);
                credit.Part.transform.localRotation = Quaternion.Euler(45f, 0f, 0f);
                glows.Add(credit);
            }
            model.Glows = glows.ToArray();
            model.Beacon = CreateBox("Beacon", root, new Vector3(0.76f, 3.2f, -0.4f),
                                     new Vector3(0.055f, 0.055f, 0.055f), KioskOrange, 0f, 0.15f, KioskGlass);

            // A few bricks on the counter, a tenth of the size of the real
            // ones, and more of them on the shelves.
            Vector3 brick = new Vector3(0.2f, 0.1f, 0.1f);
            model.Wares = new Renderer[KioskWareHues.Length];
            model.WareRest = new Vector3[KioskWareHues.Length];
            for (int i = 0; i < model.Wares.Length; i++)
            {
                bool upper = i == model.Wares.Length - 1;
                Vector3 position = upper
                    ? new Vector3(0.37f, KioskSill + 0.15f, 0.3f)
                    : new Vector3(0.5f - 0.26f * i, KioskSill + 0.05f, 0.3f);
                model.Wares[i] = CreateBox("Ware", root, position, brick, White, 0f, 0f, KioskDark);
                model.WareRest[i] = position;
            }
            model.Stock = new Renderer[KioskStockHues.Length];
            for (int i = 0; i < model.Stock.Length; i++)
            {
                Vector3 position = new Vector3(-0.235f * (i % 4), 1.365f + 0.42f * (i / 4), -front + 0.14f);
                model.Stock[i] = CreateBox("Stock", inside, position, brick, White, 0f, 0f, KioskDark);
            }

            // The vendor: the build of anyone in the street, in an apron and
            // a hat with a brim.
            Transform vendor = CreatePivot("Vendor", inside, VendorSpot);
            model.Upper = CreatePivot("Upper", vendor, new Vector3(0f, HipHeight, 0f));
            model.Neck = CreatePivot("Neck", model.Upper, new Vector3(0f, 0.65f, 0f));
            Vector3 arm = new Vector3(0.11f, ArmLength, 0.13f);
            model.Vendor = new[]
            {
                CreateBox("Torso", model.Upper, new Vector3(0f, 0.325f, 0f),
                          new Vector3(0.5f, 0.65f, 0.26f), KioskOrange, 0f, 0f, VendorCoat),
                CreateBox("Apron", model.Upper, new Vector3(0f, 0.23f, 0.135f),
                          new Vector3(0.36f, 0.46f, 0.02f), KioskOrange, 0f, 0f, VendorApron),
                CreateBox("Legs", vendor, new Vector3(0f, 0.425f, 0f),
                          new Vector3(0.42f, LegLength, 0.2f), KioskOrange, 0f, 0f, VendorTrousers),
                CreateBox("Arm L", model.Upper, new Vector3(-ShoulderOffset, 0.31f, 0f), arm,
                          KioskOrange, 0f, 0f, VendorCoat),
                CreateBox("Arm R", model.Upper, new Vector3(ShoulderOffset, 0.31f, 0f), arm,
                          KioskOrange, 0f, 0f, VendorCoat),
                CreateBox("Head", model.Neck, new Vector3(0f, 0.13f, 0f),
                          new Vector3(0.26f, 0.26f, 0.26f), KioskOrange, 0f, 0f, VendorSkin),
                CreateBox("Brim", model.Neck, new Vector3(0f, 0.275f, 0f),
                          new Vector3(0.4f, 0.03f, 0.4f), KioskOrange, 0f, 0f, VendorHat),
                CreateBox("Crown", model.Neck, new Vector3(0f, 0.335f, 0f),
                          new Vector3(0.2f, 0.09f, 0.2f), KioskOrange, 0f, 0f, VendorHat)
            };
            model.Arm = model.Vendor[3].transform;
            model.Visor = CreateBox("Visor", model.Neck, new Vector3(0f, 0.15f, 0.125f),
                                    new Vector3(0.2f, 0.055f, 0.03f), KioskOrange, 0f, 0f, VisorBody);
            return model;
        }

        /// <param name="shut">Its fill while the kiosk is closed.</param>
        /// <param name="roll">Degrees it is turned by in the plane it faces out of.</param>
        private KioskGlow KioskLight(string partName, Transform parent, Vector3 position, Vector3 size,
                                     int hue, float lines, float fill, float shut = 0f, float roll = 0f)
        {
            Renderer part = CreateBox(partName, parent, position, size, KioskOrange, lines, fill, KioskGlass);
            if (roll != 0f) part.transform.localRotation = Quaternion.Euler(0f, 0f, roll);
            return new KioskGlow { Part = part, Hue = hue, Lines = lines, Fill = fill, Shut = shut };
        }

        /// <summary>
        /// How far the view can rise above its usual height at a place. The
        /// awning of a kiosk hangs over where its customers stand. It is only
        /// drawn, and a jump would carry the view straight through it.
        /// </summary>
        private float Headroom(Vector3 position)
        {
            IReadOnlyList<NeonKiosk> kiosks = world.Kiosks;
            float outTo = KioskAwningOut + KioskHeadClearance;
            float aside = 0.5f * NeonCityWorld.KioskLength + 0.04f + KioskHeadClearance;
            for (int i = 0; i < kiosks.Count; i++)
            {
                // Across the counter, and out from the wall.
                NeonKiosk kiosk = kiosks[i];
                float dx = position.x - kiosk.Center.x;
                float dz = position.z - kiosk.Center.y;
                float across = dz * kiosk.Facing.x - dx * kiosk.Facing.y;
                float outward = dx * kiosk.Facing.x + dz * kiosk.Facing.y;
                if (Mathf.Abs(across) > aside || Mathf.Abs(outward) > outTo) continue;

                // The view also rocks with every step.
                return Mathf.Max(0f, KioskAwningLow - KioskHeadClearance - config.EyeHeight - StepBob);
            }
            return float.PositiveInfinity;
        }

        /// <summary>
        /// A sale shows on the kiosk that made it: its lights swell and fade,
        /// the bricks on its counter hop, one after the other, and the vendor
        /// waves. Gives how much brighter the kiosk is for it, from 0 to 1.
        /// </summary>
        private float CheerKiosk(KioskModel model, bool open)
        {
            float since = Time.time - LastSaleTime;
            bool lively = open && since >= 0f && since < KioskCheerTime;
            if (!lively && !model.Lively) return 0f;

            model.Lively = lively;
            if (!lively)
            {
                // Over: back to how the kiosk looks otherwise.
                PaintKiosk(model, model.Look);
                for (int i = 0; i < model.Wares.Length; i++)
                {
                    model.Wares[i].transform.SetLocalPositionAndRotation(
                        model.WareRest[i], Quaternion.identity);
                }
                PoseLimb(model.Arm, VendorShoulder, 0f, 0f, ArmLength);
                return 0f;
            }

            float glow = 1f - Mathf.SmoothStep(0f, 1f, since / KioskCheerTime);
            PaintKiosk(model, model.Look, glow);

            for (int i = 0; i < model.Wares.Length; i++)
            {
                // Up and down once, with a wobble on the way.
                float hop = Mathf.Clamp01((since - KioskHopGap * i) / KioskHopTime);
                model.Wares[i].transform.SetLocalPositionAndRotation(
                    model.WareRest[i] + new Vector3(0f, KioskHopHeight * 4f * hop * (1f - hop), 0f),
                    Quaternion.Euler(0f, 0f, 14f * Mathf.Sin(2f * Mathf.PI * hop)));
            }

            // The arm goes up, swings twice and comes down again.
            float up = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.16f, since)) *
                       (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(
                           KioskCheerTime - 0.2f, KioskCheerTime, since)));
            PoseLimb(model.Arm, VendorShoulder, -132f * up,
                     26f * up * Mathf.Sin(2f * Mathf.PI * 2f * since / KioskCheerTime), ArmLength);
            return glow;
        }

        /// <summary>
        /// The shutter comes down when a patrol is out and goes up when it has
        /// been called off. The mast blinks. The vendor breathes, looks about,
        /// and looks at a customer who steps up to the counter.
        /// </summary>
        private void AnimateKiosk(KioskModel model, bool open, Vector3 eye, float distance)
        {
            float shut = open ? 0f : 1f;
            if (model.Shut >= 0f)
                shut = Mathf.MoveTowards(model.Shut, shut, Time.deltaTime / KioskShutterTime);
            if (shut != model.Shut)
            {
                model.Shut = shut;
                model.Shutter.localScale = new Vector3(1f, Mathf.Max(shut, 0.01f), 1f);
                model.Shutter.gameObject.SetActive(shut > 0f);
                model.Inside.gameObject.SetActive(shut < 1f);
            }

            bool beacon = open && Mathf.Repeat(Time.time, KioskBeaconEvery) < KioskBeaconOn;
            if (beacon != model.BeaconLit)
            {
                model.BeaconLit = beacon;
                Paint(model.Beacon, KioskOrange, 0f, beacon ? 2.2f : 0.15f, KioskGlass, NoFx);
            }

            if (shut >= 1f || distance > KioskLightDistance) return;

            // Every vendor keeps their own time.
            float clock = Time.time + model.Root.localPosition.x;
            model.Upper.localPosition = new Vector3(0f, HipHeight + 0.008f * Mathf.Sin(clock * 1.8f), 0f);

            Vector3 customer = model.Root.InverseTransformPoint(eye) - VendorSpot;
            bool noticed = mode == NeonGameMode.Play && customer.z > 0.4f &&
                           customer.x * customer.x + customer.z * customer.z < VendorNotice * VendorNotice;
            float target = noticed
                ? Mathf.Clamp(Mathf.Atan2(customer.x, customer.z) * Mathf.Rad2Deg, -MaxHeadTurn, MaxHeadTurn)
                : 16f * Mathf.Sin(clock * 0.55f);
            model.HeadYaw = Mathf.Lerp(model.HeadYaw, target, 1f - Mathf.Exp(-Time.deltaTime / 0.16f));
            model.Neck.localRotation = Quaternion.Euler(0f, model.HeadYaw, 0f);
        }

        /// <summary>The kiosk the ray reaches first within the distance, or -1.</summary>
        private int FindKiosk(Ray ray, float maxDistance, out float hitDistance)
        {
            IReadOnlyList<NeonKiosk> kiosks = world.Kiosks;
            float height = NeonCityWorld.KioskHeight;
            int found = -1;
            for (int i = 0; i < kiosks.Count; i++)
            {
                NeonKiosk kiosk = kiosks[i];
                float dx = kiosk.Center.x - playerPosition.x;
                float dz = kiosk.Center.y - playerPosition.z;
                if (dx * dx + dz * dz > 8f * 8f) continue;

                var bounds = new Bounds(
                    new Vector3(kiosk.Center.x, height * 0.5f, kiosk.Center.y),
                    new Vector3(kiosk.HalfSize.x * 2f, height, kiosk.HalfSize.y * 2f));
                if (!bounds.IntersectRay(ray, out float distance) || distance > maxDistance) continue;
                maxDistance = distance;
                found = i;
            }
            hitDistance = maxDistance;
            return found;
        }

        /// <summary>
        /// Builds the kiosks near the camera, keeps their look in step with
        /// the game and lets the nearest ones light the alley.
        /// </summary>
        private void UpdateKiosks()
        {
            IReadOnlyList<NeonKiosk> kiosks = world.Kiosks;
            if (kiosks.Count == 0) return;

            Vector3 eye = cameraComponent.transform.position;
            bool open = KioskOpen;
            int lit = mode == NeonGameMode.Play && !inventoryOpen ? targetKiosk : -1;

            kioskTimer -= Time.deltaTime;
            bool sweep = kioskTimer <= 0f;
            if (sweep) kioskTimer = 0.25f;
            bool repaint = kioskPalette != config.Palette;
            kioskPalette = config.Palette;

            for (int i = 0; i < kiosks.Count; i++)
            {
                KioskModel model = kioskModels[i];
                float dx = kiosks[i].Center.x - eye.x;
                float dz = kiosks[i].Center.y - eye.z;
                float distance = Mathf.Sqrt(dx * dx + dz * dz);
                if (sweep)
                {
                    // Built when first seen up close, then only switched on and off.
                    float range = KioskDrawDistance + (model != null && model.Shown ? 12f : 0f);
                    bool shown = distance < range;
                    if (model == null && shown)
                        model = kioskModels[i] = CreateKioskModel(kiosks[i]);
                    if (model != null && shown != model.Shown)
                    {
                        model.Shown = shown;
                        model.Root.gameObject.SetActive(shown);
                    }
                }
                if (model == null || !model.Shown) continue;

                int look = !open ? KioskClosedLook : i == lit ? KioskLitLook : KioskOpenLook;
                if (look != model.Look || repaint) PaintKiosk(model, look);
                float cheer = i == saleKiosk ? CheerKiosk(model, open) : 0f;
                AnimateKiosk(model, open, eye, distance);

                if (!open || distance >= KioskLightDistance) continue;
                float level = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(
                    KioskLightDistance - 10f, KioskLightDistance, distance));
                Vector3 facing = new Vector3(kiosks[i].Facing.x, 0f, kiosks[i].Facing.y);
                Vector3 lamp = new Vector3(kiosks[i].Center.x, 2f, kiosks[i].Center.y) + facing * 0.9f;
                Vector3 glow = new Vector3(KioskOrange.r, KioskOrange.g, KioskOrange.b) *
                               (10f * level * (1f + cheer));
                lights.Submit(new NeonLight(lamp, glow, 9f, 0.5f, facing, 0.35f));
            }
        }

        /// <summary>
        /// Open, the booth is lit from inside, and its sign, its bulbs and its
        /// awning glow. Under the crosshair the whole frame lights up. Closed,
        /// the shutter is down, the lights are out and the sign is a red board.
        /// </summary>
        /// <param name="cheer">How much brighter a sale makes it, from 0 to 1.</param>
        private void PaintKiosk(KioskModel model, int look, float cheer = 0f)
        {
            model.Look = look;
            bool closed = look == KioskClosedLook;
            bool lit = look == KioskLitLook;
            Color hue = closed ? Red : KioskOrange;
            Vector4[] palette = world.Palette;

            for (int i = 0; i < model.Shell.Length; i++)
            {
                Paint(model.Shell[i], hue, lit ? 1f : closed ? 0.2f : KioskLines[i], 0f,
                      KioskSteel[i] ? KioskDark : KioskPaint, NoFx);
            }
            foreach (Renderer slat in model.Slats)
                Paint(slat, hue, 0.45f, 0f, KioskDark, NoFx);

            float gain = (lit ? 1.25f : 1f) * (1f + 1.3f * cheer);
            foreach (KioskGlow glow in model.Glows)
            {
                Color color = glow.Hue == KioskHueOwn || closed ? hue
                    : glow.Hue == KioskHueCredits ? KioskGold
                    : glow.Hue == KioskHueWhite ? White
                    : (Color)palette[Mathf.Clamp(glow.Hue, 0, palette.Length - 1)];
                // Closed, what stays on keeps its outline and the rest goes dark.
                float lines = !closed || glow.Shut > 0f ? glow.Lines : 0.15f * glow.Lines;
                Paint(glow.Part, color, lines, closed ? glow.Shut : glow.Fill * gain, KioskGlass, NoFx);
            }

            for (int i = 0; i < model.Wares.Length; i++)
            {
                Color ware = palette[Mathf.Clamp(KioskWareHues[i], 0, palette.Length - 1)];
                Paint(model.Wares[i], ware, closed ? 0.25f : 1f, closed ? 0f : 0.35f, KioskDark, NoFx);
            }
            for (int i = 0; i < model.Stock.Length; i++)
            {
                Color ware = palette[Mathf.Clamp(KioskStockHues[i], 0, palette.Length - 1)];
                Paint(model.Stock[i], ware, 0.9f, 0.3f, KioskDark, NoFx);
            }

            for (int i = 0; i < model.Vendor.Length; i++)
                Paint(model.Vendor[i], hue, lit ? 1f : 0.75f, 0f, VendorBodies[i], NoFx);
            Paint(model.Visor, hue, 0f, closed ? 0f : 2.4f * gain, VisorBody, NoFx);
        }
    }
}
