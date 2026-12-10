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

        private static readonly Color KioskOrange = new Color(1f, 0.3f, 0.04f);
        private static readonly Vector4 KioskPaint = new Vector4(0.045f, 0.032f, 0.022f, 0.4f);
        private static readonly Vector4 KioskDark = new Vector4(0.012f, 0.011f, 0.010f, 0.3f);
        private static readonly Vector4 KioskGlass = new Vector4(0.02f, 0.016f, 0.012f, 0.9f);

        private sealed class KioskModel
        {
            public Transform Root;
            public Renderer[] Shell;
            public Renderer Hatch;
            public Renderer Sign;
            public Renderer Lamp;
            public Renderer[] Wares;
            public bool Shown = true;
            public int Look = -1;
        }

        // The shell in the order it is built: base, counter, back, two posts,
        // roof and awning. Line brightness of each while nobody aims at it.
        private static readonly float[] KioskLines = { 0.4f, 0.55f, 0.25f, 0.4f, 0.4f, 0.45f, 0.55f };

        // The bricks on the counter: which palette hue each one shows.
        private static readonly int[] KioskWareHues = { 0, 3, 5, 1 };

        private readonly int[] bagByColor = new int[6];
        private int bagCount;
        private int bagWorth;
        private int credits;

        private KioskModel[] kioskModels;
        private Transform kioskGroup;
        private float kioskTimer;
        private int targetKiosk = -1;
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
            LastSaleTime = Time.time;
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
        // through them. Here they get a body and a light.

        private void CreateKiosks()
        {
            kioskModels = new KioskModel[world.Kiosks.Count];
            kioskGroup = new GameObject("Kiosks").transform;
            kioskGroup.SetParent(transform, false);
            kioskPalette = config.Palette;
        }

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
            Transform awning = CreatePivot("Awning", root, new Vector3(0f, 2.3f, front - 0.05f));
            awning.localRotation = Quaternion.Euler(18f, 0f, 0f);

            var model = new KioskModel { Root = root, Shell = new Renderer[KioskLines.Length] };
            model.Shell[0] = CreateBox("Base", root, new Vector3(0f, 0.5f, -0.05f),
                                       new Vector3(length, 1f, 0.9f), KioskOrange, 0f, 0f, KioskPaint);
            model.Shell[1] = CreateBox("Counter", root, new Vector3(0f, 1.03f, 0f),
                                       new Vector3(length + 0.08f, 0.06f, 1f),
                                       KioskOrange, 0f, 0f, KioskDark);
            model.Shell[2] = CreateBox("Back", root, new Vector3(0f, 1.68f, -front + 0.12f),
                                       new Vector3(length, 1.24f, 0.24f), KioskOrange, 0f, 0f, KioskPaint);
            for (int end = 0; end < 2; end++)
            {
                float side = end == 0 ? -1f : 1f;
                model.Shell[3 + end] = CreateBox(
                    "Post", root, new Vector3((length * 0.5f - 0.06f) * side, 1.68f, 0.06f),
                    new Vector3(0.12f, 1.24f, 0.64f), KioskOrange, 0f, 0f, KioskPaint);
            }
            model.Shell[5] = CreateBox("Roof", root, new Vector3(0f, 2.36f, 0f),
                                       new Vector3(length + 0.08f, 0.12f, 1f),
                                       KioskOrange, 0f, 0f, KioskDark);
            model.Shell[6] = CreateBox("Awning", awning, new Vector3(0f, 0f, 0.3f),
                                       new Vector3(length + 0.08f, 0.04f, 0.6f),
                                       KioskOrange, 0f, 0f, KioskDark);

            // The hatch glows while the vendor is in. The sign and the lamp
            // under the awning are what shows from the far end of the alley.
            model.Hatch = CreateBox("Hatch", root, new Vector3(0f, 1.66f, -front + 0.255f),
                                    new Vector3(length - 0.3f, 1.08f, 0.03f),
                                    KioskOrange, 0f, 0f, KioskGlass);
            model.Sign = CreateBox("Sign", root, new Vector3(0f, 2.55f, 0.2f),
                                   new Vector3(1.2f, 0.18f, 0.06f), KioskOrange, 0f, 0f, KioskGlass);
            model.Lamp = CreateBox("Lamp", root, new Vector3(0f, 2.26f, 0.3f),
                                   new Vector3(0.5f, 0.05f, 0.08f), KioskOrange, 0f, 0f, KioskGlass);

            // A few bricks on the counter, a tenth of the size of the real ones.
            model.Wares = new Renderer[KioskWareHues.Length];
            for (int i = 0; i < model.Wares.Length; i++)
            {
                bool upper = i == model.Wares.Length - 1;
                Vector3 position = upper
                    ? new Vector3(-0.47f, 1.18f, 0.24f)
                    : new Vector3(-0.6f + 0.26f * i, 1.11f, 0.24f);
                model.Wares[i] = CreateBox("Ware", root, position, new Vector3(0.2f, 0.1f, 0.1f),
                                           White, 0f, 0f, KioskDark);
            }
            return model;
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

                if (!open || distance >= KioskLightDistance) continue;
                float level = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(
                    KioskLightDistance - 10f, KioskLightDistance, distance));
                Vector3 facing = new Vector3(kiosks[i].Facing.x, 0f, kiosks[i].Facing.y);
                Vector3 lamp = new Vector3(kiosks[i].Center.x, 2f, kiosks[i].Center.y) + facing * 0.9f;
                Vector3 glow = new Vector3(KioskOrange.r, KioskOrange.g, KioskOrange.b) * (10f * level);
                lights.Submit(new NeonLight(lamp, glow, 9f, 0.5f, facing, 0.35f));
            }
        }

        /// <summary>
        /// Open, the hatch and the sign are lit. Under the crosshair the whole
        /// frame lights up. Closed, a shutter is down and only the sign shows,
        /// in red.
        /// </summary>
        private void PaintKiosk(KioskModel model, int look)
        {
            model.Look = look;
            bool closed = look == KioskClosedLook;
            bool lit = look == KioskLitLook;
            Color hue = closed ? Red : KioskOrange;

            for (int i = 0; i < model.Shell.Length; i++)
            {
                Paint(model.Shell[i], hue, lit ? 1f : closed ? 0.2f : KioskLines[i], 0f,
                      i == 1 || i >= 5 ? KioskDark : KioskPaint, NoFx);
            }
            // The hatch stays dim enough for the prompt in front of it to be read.
            Paint(model.Hatch, hue, closed ? 0.5f : 0.6f, closed ? 0f : lit ? 0.3f : 0.2f,
                  closed ? KioskDark : KioskGlass, NoFx);
            Paint(model.Sign, hue, 0f, closed ? 0.8f : lit ? 2.4f : 1.8f, KioskGlass, NoFx);
            Paint(model.Lamp, hue, 0f, closed ? 0f : 2.4f, KioskGlass, NoFx);

            Vector4[] palette = world.Palette;
            for (int i = 0; i < model.Wares.Length; i++)
            {
                Color ware = palette[Mathf.Clamp(KioskWareHues[i], 0, palette.Length - 1)];
                Paint(model.Wares[i], ware, closed ? 0.25f : 1f, closed ? 0f : 0.35f, KioskDark, NoFx);
            }
        }
    }
}
