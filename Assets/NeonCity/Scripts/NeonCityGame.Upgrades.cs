using UnityEngine;
using UnityEngine.InputSystem;

namespace NeonCity
{
    /// <summary>What a kiosk sells. The order is the order of the cards in its shop and of the number keys.</summary>
    public enum NeonUpgrade
    {
        /// <summary>Bricks the bag holds.</summary>
        Bag,

        /// <summary>Seconds between two takes.</summary>
        Scanner,

        /// <summary>How far the tool reaches, in metres.</summary>
        Reach,

        /// <summary>Suspicion a take raises when nobody sees it.</summary>
        Silencer,

        /// <summary>How high the ladder goes, in metres. Nothing until the first one is bought.</summary>
        Ladder
    }

    // Upgrades. Credits buy a bigger bag, a faster scanner, a longer reach,
    // a quieter tool and a ladder, one level at a time and each level dearer
    // than the last. Any open kiosk sells them: look at it, press F for its
    // shop and then the number of an item, or click its price. Levels are
    // kept for good; a bust does not touch them.
    public sealed partial class NeonCityGame
    {
        public const int UpgradeCount = 5;

        /// <summary>The mouse is over nothing that can be clicked in the shop.</summary>
        public const int ShopNothing = -1;

        /// <summary>The mouse is over the cross that closes the shop.</summary>
        public const int ShopClose = UpgradeCount;

        private readonly int[] upgradeLevels = new int[UpgradeCount];
        private bool shopOpen;
        private int shopPointed = ShopNothing;
        private System.Func<Vector2, int> shopPointer;

        // ---- Read-only state for the HUD and effects ----------------------

        /// <summary>The shop of a kiosk is on screen. The game is paused while it is.</summary>
        public bool ShopOpen => shopOpen;

        /// <summary>
        /// What the mouse is over in the open shop: the number of an upgrade
        /// while it is on the foot of that upgrade's card, where the price
        /// is, ShopClose, or ShopNothing.
        /// </summary>
        public int ShopPointed => shopOpen ? shopPointed : ShopNothing;

        /// <summary>
        /// The HUD lays the shop out, so only the HUD knows what lies under
        /// the mouse. This gives the game a way to ask it: from a position on
        /// the screen to what ShopPointed returns.
        /// </summary>
        public void SetShopPointer(System.Func<Vector2, int> pointedAt)
        {
            shopPointer = pointedAt;
        }

        /// <summary>Time.time of the last purchase, or a large negative number.</summary>
        public float LastPurchaseTime { get; private set; } = -1000f;
        public NeonUpgrade LastPurchase { get; private set; }

        /// <summary>Time.time of the last purchase the credits did not cover.</summary>
        public float LastDeclineTime { get; private set; } = -1000f;
        public NeonUpgrade LastDecline { get; private set; }

        public int BagCapacity => Mathf.Max(1, Mathf.RoundToInt(UpgradeValue(NeonUpgrade.Bag)));
        public float TakeCooldown => Mathf.Max(0.02f, UpgradeValue(NeonUpgrade.Scanner));
        public float TakeReach => Mathf.Max(1f, UpgradeValue(NeonUpgrade.Reach));
        public float TakeSuspicion => Mathf.Max(0f, UpgradeValue(NeonUpgrade.Silencer));

        /// <summary>
        /// How long a brick takes to fly into the tool. A fast scanner cuts it
        /// short, so that the effect of one take is over before its slot is
        /// needed for another.
        /// </summary>
        public float TakeEffectDuration =>
            Mathf.Min(config.TakeEffectDuration, NeonCityDematerializer.MaxActive * TakeCooldown);

        /// <summary>How many times an upgrade has been bought.</summary>
        public int UpgradeLevel(NeonUpgrade upgrade)
        {
            return Mathf.Clamp(upgradeLevels[(int)upgrade], 0, UpgradeMaxLevel(upgrade));
        }

        public int UpgradeMaxLevel(NeonUpgrade upgrade)
        {
            NeonUpgradeStep[] steps = Steps(upgrade);
            return steps != null ? steps.Length : 0;
        }

        /// <summary>What an upgrade is worth now.</summary>
        public float UpgradeValue(NeonUpgrade upgrade)
        {
            return UpgradeValueAt(upgrade, UpgradeLevel(upgrade));
        }

        /// <summary>What an upgrade is worth at a level. Level 0 is what the game starts with.</summary>
        public float UpgradeValueAt(NeonUpgrade upgrade, int level)
        {
            NeonUpgradeStep[] steps = Steps(upgrade);
            if (level <= 0 || steps == null || steps.Length == 0) return BaseValue(upgrade);
            return steps[Mathf.Min(level, steps.Length) - 1].Value;
        }

        /// <summary>Credits for the next level, or -1 when there is none.</summary>
        public int UpgradePrice(NeonUpgrade upgrade)
        {
            int level = UpgradeLevel(upgrade);
            NeonUpgradeStep[] steps = Steps(upgrade);
            return steps != null && level < steps.Length ? Mathf.Max(0, steps[level].Price) : -1;
        }

        private NeonUpgradeStep[] Steps(NeonUpgrade upgrade)
        {
            switch (upgrade)
            {
                case NeonUpgrade.Bag: return config.BagUpgrades;
                case NeonUpgrade.Scanner: return config.ScannerUpgrades;
                case NeonUpgrade.Reach: return config.ReachUpgrades;
                case NeonUpgrade.Silencer: return config.SilencerUpgrades;
                default: return config.LadderUpgrades;
            }
        }

        private float BaseValue(NeonUpgrade upgrade)
        {
            switch (upgrade)
            {
                case NeonUpgrade.Bag: return config.BagCapacity;
                case NeonUpgrade.Scanner: return config.TakeCooldown;
                case NeonUpgrade.Reach: return config.TakeReach;
                case NeonUpgrade.Silencer: return config.TakeSuspicion;
                // There is no ladder to start with.
                default: return 0f;
            }
        }

        // ---- Buying ------------------------------------------------------

        /// <summary>F at an open kiosk opens its shop. True when it did.</summary>
        private bool TryOpenShop(Keyboard keyboard)
        {
            if (keyboard == null || !keyboard.fKey.wasPressedThisFrame) return false;
            if (targetKiosk < 0 || !KioskOpen) return false;

            shopOpen = true;
            shopPointed = ShopNothing;
            scanning = false;
            // The shop is worked with the mouse as well as with the keys.
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            // A pause is a good moment to put everything on disk.
            SaveIfDirty();
            return true;
        }

        /// <summary>Back to the street, and the mouse looks around again.</summary>
        private void CloseShop()
        {
            shopOpen = false;
            shopPointed = ShopNothing;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        /// <summary>
        /// In the shop the number keys buy, and F or Escape leaves. The mouse
        /// does the same: a click on a price buys, a click on the cross leaves.
        /// </summary>
        private void UpdateShop(Keyboard keyboard, Mouse mouse)
        {
            shopPointed = ShopNothing;
            bool clicked = false;
            if (mouse != null && shopPointer != null)
            {
                shopPointed = shopPointer(mouse.position.ReadValue());
                clicked = mouse.leftButton.wasPressedThisFrame;
            }

            bool leave = clicked && shopPointed == ShopClose;
            if (keyboard != null)
                leave |= keyboard.fKey.wasPressedThisFrame || keyboard.escapeKey.wasPressedThisFrame;
            if (leave)
            {
                CloseShop();
                return;
            }

            if (clicked && shopPointed >= 0 && shopPointed < UpgradeCount)
                BuyUpgrade((NeonUpgrade)shopPointed);
            if (keyboard == null) return;

            for (int i = 0; i < UpgradeCount; i++)
            {
                if (keyboard[Key.Digit1 + i].wasPressedThisFrame ||
                    keyboard[Key.Numpad1 + i].wasPressedThisFrame)
                {
                    BuyUpgrade((NeonUpgrade)i);
                }
            }
        }

        private void BuyUpgrade(NeonUpgrade upgrade)
        {
            int price = UpgradePrice(upgrade);
            if (!KioskOpen || price < 0) return;

            if (credits < price)
            {
                // The HUD says how much is missing.
                LastDeclineTime = Time.time;
                LastDecline = upgrade;
                return;
            }

            credits -= price;
            upgradeLevels[(int)upgrade] = UpgradeLevel(upgrade) + 1;
            LastPurchaseTime = Time.time;
            LastPurchase = upgrade;
            SaveGame();
        }
    }
}
