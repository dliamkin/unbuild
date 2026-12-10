using UnityEngine;
using UnityEngine.InputSystem;

namespace NeonCity
{
    /// <summary>What a kiosk sells. The order is the order on its board and of the number keys.</summary>
    public enum NeonUpgrade
    {
        /// <summary>Bricks the bag holds.</summary>
        Bag,

        /// <summary>Seconds between two takes.</summary>
        Scanner,

        /// <summary>How far the tool reaches, in metres.</summary>
        Reach,

        /// <summary>Suspicion a take raises when nobody sees it.</summary>
        Silencer
    }

    // Upgrades. Credits buy a bigger bag, a faster scanner, a longer reach
    // and a quieter tool, one level at a time and each level dearer than the
    // last. Any open kiosk sells them: look at it and press the number on
    // its board. Levels are kept for good; a bust does not touch them.
    public sealed partial class NeonCityGame
    {
        public const int UpgradeCount = 4;

        private readonly int[] upgradeLevels = new int[UpgradeCount];

        // ---- Read-only state for the HUD and effects ----------------------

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
                default: return config.SilencerUpgrades;
            }
        }

        private float BaseValue(NeonUpgrade upgrade)
        {
            switch (upgrade)
            {
                case NeonUpgrade.Bag: return config.BagCapacity;
                case NeonUpgrade.Scanner: return config.TakeCooldown;
                case NeonUpgrade.Reach: return config.TakeReach;
                default: return config.TakeSuspicion;
            }
        }

        // ---- Buying ------------------------------------------------------

        /// <summary>At a kiosk, the number keys buy what its board lists.</summary>
        private void UpdateShop(Keyboard keyboard)
        {
            if (targetKiosk < 0 || keyboard == null) return;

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
