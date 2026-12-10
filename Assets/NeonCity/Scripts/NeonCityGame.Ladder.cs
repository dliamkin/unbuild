using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NeonCity
{
    /// <summary>Why Q did not stand the ladder up.</summary>
    public enum NeonLadderRefusal
    {
        /// <summary>There is no ladder yet. A kiosk sells one.</summary>
        NoLadder,

        /// <summary>No wall close enough in front, or no room at its foot.</summary>
        NoWall
    }

    // The ladder. A kiosk sells one, and longer ones after it. Q stands it
    // against the wall the player faces. From then on W and S climb, and the
    // tool works as it does in the street, only from higher up, where the
    // bricks pay more. The player stays on the ladder's own line up the wall,
    // so there is nothing to fall off and nothing to walk into: the ladder
    // ends where the wall does, or under a sign that hangs in its way. Coming
    // down takes time, though, and an officer at the foot of the ladder is
    // as close as one in the street.
    public sealed partial class NeonCityGame
    {
        private const float LadderSetReach = 2.6f;      // from the player to the wall
        private const float LadderStand = 0.75f;        // from the wall to where the player stands
        private const float LadderSide = 0.5f;          // the ladder is this far to the player's left
        private const float LadderWallEnd = 0.8f;       // kept clear at both ends of a wall
        private const float LadderMinClimb = 1f;        // nothing lower is worth a ladder
        private const float LadderHalfWidth = 0.25f;    // of the ladder, lamps and feet included
        private const float LadderBody = 0.35f;         // room round the climber, each way
        private const float LadderHeadroom = 0.3f;      // from the view up to a sign overhead
        // Light strips lie flatter on their wall than this, and the ladder
        // stands in front of them. Whatever sticks out further is in its way.
        private const float LadderWallSkin = 0.15f;
        private const float LadderMountTime = 0.3f;
        private const float LadderFastFactor = 1.5f;
        private const float LadderSlideSpeed = 10f;
        private const float LadderRunOut = 28f;         // metres a second it extends at
        private const float LadderRunIn = 60f;
        private const float LadderBobRate = 6f;         // of the view, in radians for a metre climbed

        private const float LadderRailGap = 0.4f;
        private const float LadderRailWidth = 0.04f;
        private const float LadderOffWall = 0.18f;      // the rails stay outside LadderWallSkin
        private const float LadderRungSpacing = 0.35f;
        private const float LadderHandhold = 1f;        // of rail above the highest place to stand
        private const int LadderBracketEvery = 8;       // rungs between two holds on the wall

        private static readonly Color LadderLime = new Color(0.48f, 1f, 0.045f);
        private static readonly Vector4 LadderSteel = new Vector4(0.035f, 0.04f, 0.03f, 0.55f);
        private static readonly Vector4 LadderFx = new Vector4(0f, 0f, 0f, 1f);

        private bool ladderUp;
        private bool ladderSliding;
        private float ladderHeight;
        private float ladderTop;
        private Vector2 ladderOutward;
        private Vector3 ladderFrom;
        private float ladderBlend = 1f;

        // Where the ladder would go if Q were pressed now.
        private bool ladderSpot;
        private Vector2 ladderSpotBase;
        private Vector2 ladderSpotFoot;
        private Vector2 ladderSpotOutward;
        private float ladderSpotTop;
        private bool ladderSpotSign;

        private Transform ladderRoot;
        private Transform[] ladderRails;
        private Transform[] ladderCaps;
        private readonly List<GameObject> ladderRungs = new List<GameObject>();
        private readonly List<GameObject> ladderBrackets = new List<GameObject>();
        private int ladderRungsShown;
        private int ladderBracketsShown;
        private float ladderOut;

        // ---- Read-only state for the HUD ---------------------------------

        public bool HasLadder => UpgradeLevel(NeonUpgrade.Ladder) > 0;

        /// <summary>How high the ladder the player owns goes, in metres.</summary>
        public float LadderLength => Mathf.Max(0f, UpgradeValue(NeonUpgrade.Ladder));

        /// <summary>The ladder stands against a wall and the player is on it.</summary>
        public bool OnLadder => ladderUp;

        /// <summary>How high the player stands on it, in metres above the street.</summary>
        public float LadderHeight => ladderUp ? ladderHeight : 0f;

        /// <summary>
        /// How high it goes at the wall it stands against, or would go at the
        /// wall in front. A wall lower than the ladder is as far as it goes,
        /// and so is a sign in its way.
        /// </summary>
        public float LadderTop => ladderUp ? ladderTop : ladderSpot ? ladderSpotTop : 0f;

        /// <summary>Q would stand the ladder against the wall in front.</summary>
        public bool CanSetLadder => ladderSpot;

        /// <summary>At the wall in front, a sign is what keeps the ladder from going higher.</summary>
        public bool LadderUnderSign => ladderSpot && ladderSpotSign;

        /// <summary>Time.time of the last Q that found nowhere for the ladder.</summary>
        public float LastLadderRefusalTime { get; private set; } = -1000f;
        public NeonLadderRefusal LastLadderRefusal { get; private set; }

        // ---- Up and down -------------------------------------------------

        /// <summary>Looks for a place for the ladder, and answers Q.</summary>
        private void UpdateLadder(Keyboard keyboard)
        {
            // Not at a kiosk or a dumpster: there the crosshair means those.
            ladderSpot = !ladderUp && !Climbing && HasLadder &&
                         targetKiosk < 0 && targetDumpster < 0 && FindLadderSpot();

            if (keyboard == null || !keyboard.qKey.wasPressedThisFrame || Climbing) return;
            if (ladderUp)
            {
                // Down the rails, and off at the bottom.
                ladderSliding = true;
            }
            else if (ladderSpot)
            {
                SetLadder();
            }
            else
            {
                LastLadderRefusalTime = Time.time;
                LastLadderRefusal = HasLadder ? NeonLadderRefusal.NoWall : NeonLadderRefusal.NoLadder;
            }
        }

        /// <summary>
        /// The wall straight ahead, if it is close enough and there is room
        /// to stand at it. The player ends up in front of the place they
        /// looked at, with the ladder at their left hand: that leaves the
        /// wall in front of them clear for the tool.
        /// </summary>
        private bool FindLadderSpot()
        {
            Vector2 from = new Vector2(playerPosition.x, playerPosition.z);
            float heading = yaw * Mathf.Deg2Rad;
            Vector2 ahead = new Vector2(Mathf.Sin(heading), Mathf.Cos(heading));
            if (!world.TryFindWall(from, ahead, LadderSetReach, LadderWallEnd,
                                   out Vector2 wall, out Vector2 outward, out float height))
            {
                return false;
            }

            Vector2 left = new Vector2(outward.y, -outward.x);
            Vector2 foot = wall + outward * LadderStand;
            Vector2 ladderFoot = foot + left * LadderSide;
            if (world.IsBlocked(new Vector3(foot.x, 0f, foot.y)) ||
                world.IsBlocked(new Vector3(ladderFoot.x, 0f, ladderFoot.y)))
            {
                return false;
            }

            // A wall lower than the ladder is as far as the ladder goes. So is
            // a sign over the ladder or the climber: the signs are only drawn,
            // and the view would pass straight through one.
            float top = Mathf.Min(LadderLength, height);
            Vector2 near = wall + left * (LadderSide + LadderHalfWidth) + outward * LadderWallSkin;
            Vector2 far = wall - left * LadderBody + outward * (LadderStand + LadderBody);
            float under = signs == null
                ? float.PositiveInfinity
                : signs.ClearHeight(Vector2.Min(near, far), Vector2.Max(near, far)) -
                  config.EyeHeight - LadderHeadroom;
            bool sign = under < top;
            if (sign) top = under;
            if (top < LadderMinClimb) return false;

            ladderSpotBase = wall + left * LadderSide;
            ladderSpotFoot = foot;
            ladderSpotOutward = outward;
            ladderSpotTop = top;
            ladderSpotSign = sign;
            return true;
        }

        private void SetLadder()
        {
            ladderUp = true;
            ladderSliding = false;
            ladderHeight = 0f;
            ladderTop = ladderSpotTop;
            ladderOutward = ladderSpotOutward;
            ladderSpot = false;

            // The view is carried over to the ladder from where it is, which
            // may be in the air.
            ladderFrom = cameraComponent.transform.position;
            ladderBlend = 0f;
            Land();
            playerPosition = new Vector3(ladderSpotFoot.x, 0f, ladderSpotFoot.y);

            if (ladderRoot == null) CreateLadderModel();
            ladderRoot.SetPositionAndRotation(
                new Vector3(ladderSpotBase.x, 0f, ladderSpotBase.y),
                Quaternion.LookRotation(new Vector3(ladderOutward.x, 0f, ladderOutward.y), Vector3.up));
            // It runs out from the ground up, whatever was left of it elsewhere.
            ladderOut = 0f;
        }

        /// <summary>
        /// W and S on the ladder. False once the player has stepped off it:
        /// from then on the keys are for walking again.
        /// </summary>
        private bool ClimbLadder(Keyboard keyboard)
        {
            float climb = 0f;
            bool aside = false;
            bool fast = false;
            if (keyboard != null)
            {
                if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) climb += 1f;
                if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) climb -= 1f;
                aside = keyboard.aKey.isPressed || keyboard.dKey.isPressed ||
                        keyboard.leftArrowKey.isPressed || keyboard.rightArrowKey.isPressed;
                fast = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
            }

            // Nobody steps off before they are properly on.
            bool settled = ladderBlend >= 1f;
            if (ladderSliding)
            {
                ladderHeight = Mathf.MoveTowards(ladderHeight, 0f, LadderSlideSpeed * Time.deltaTime);
                if (ladderHeight <= 0f && settled)
                {
                    StowLadder();
                    return false;
                }
            }
            else
            {
                // At the foot of the ladder a step back or aside is a step off it.
                if (ladderHeight <= 0f && settled && (climb < 0f || (aside && climb == 0f)))
                {
                    StowLadder();
                    return false;
                }

                float before = ladderHeight;
                float speed = config.ClimbSpeed * (fast ? LadderFastFactor : 1f);
                ladderHeight = Mathf.Clamp(ladderHeight + climb * speed * Time.deltaTime, 0f, ladderTop);
                // Hand over hand: the view and the tool rock as they do with a step.
                bob += Mathf.Abs(ladderHeight - before) * LadderBobRate;
            }

            ladderBlend = Mathf.MoveTowards(ladderBlend, 1f, Time.deltaTime / LadderMountTime);
            Vector3 along = new Vector3(-ladderOutward.y, 0f, ladderOutward.x);
            Vector3 eye = new Vector3(playerPosition.x,
                                      config.EyeHeight + ladderHeight + Mathf.Sin(bob) * 0.02f,
                                      playerPosition.z) +
                          along * (Mathf.Sin(bob * 0.5f) * 0.012f);
            if (ladderBlend < 1f)
                eye = Vector3.Lerp(ladderFrom, eye, Mathf.SmoothStep(0f, 1f, ladderBlend));
            cameraComponent.transform.position = eye;
            return true;
        }

        /// <summary>Off the ladder. It runs in by itself and is carried along again.</summary>
        private void StowLadder()
        {
            ladderUp = false;
            ladderSliding = false;
            ladderHeight = 0f;
        }

        /// <summary>Off the ladder at once, with nothing left standing. For a reset.</summary>
        private void LeaveLadder()
        {
            StowLadder();
            ladderSpot = false;
            ladderBlend = 1f;
            ladderOut = 0f;
            if (ladderRoot != null) ladderRoot.gameObject.SetActive(false);
        }

        // ---- The ladder itself -------------------------------------------
        // Two rails with a lamp on the end of each, rungs between them and a
        // hold on the wall every few rungs. It runs out of the ground when it
        // is set and back in when the player steps off.

        private void CreateLadderModel()
        {
            // Local +Z points out from the wall; the rungs run along X.
            ladderRoot = new GameObject("Ladder").transform;
            ladderRoot.SetParent(transform, false);

            ladderRails = new Transform[2];
            ladderCaps = new Transform[2];
            for (int side = 0; side < 2; side++)
            {
                float x = (side == 0 ? -0.5f : 0.5f) * LadderRailGap;
                Renderer rail = CreateBox("Rail", ladderRoot, new Vector3(x, 0.5f, LadderOffWall),
                                          new Vector3(LadderRailWidth, 1f, 0.055f), LadderLime, 0.6f, 0f, LadderSteel);
                Paint(rail, LadderLime, 0.6f, 0f, LadderSteel, LadderFx);
                ladderRails[side] = rail.transform;

                // The lamps show from the street how far up the ladder goes.
                ladderCaps[side] = CreateBox("Lamp", ladderRoot, new Vector3(x, 1f, LadderOffWall),
                                             new Vector3(0.065f, 0.05f, 0.08f), LadderLime, 0f, 1.6f,
                                             LadderSteel).transform;
                CreateBox("Foot", ladderRoot, new Vector3(x, 0.02f, LadderOffWall + 0.01f),
                          new Vector3(0.09f, 0.04f, 0.14f), LadderLime, 0.4f, 0f, LadderSteel);
            }
            ladderRoot.gameObject.SetActive(false);
        }

        private GameObject CreateLadderRung(int index)
        {
            Renderer rung = CreateBox("Rung", ladderRoot,
                                      new Vector3(0f, (index + 1) * LadderRungSpacing, LadderOffWall),
                                      new Vector3(LadderRailGap - LadderRailWidth, 0.03f, 0.04f),
                                      LadderLime, 0.5f, 0f, LadderSteel);
            Paint(rung, LadderLime, 0.5f, 0f, LadderSteel, LadderFx);
            return rung.gameObject;
        }

        /// <summary>A pair of arms from the rails to the wall, between two rungs.</summary>
        private GameObject CreateLadderBracket(int index)
        {
            float height = ((index + 1) * LadderBracketEvery - 0.5f) * LadderRungSpacing;
            Transform pair = CreatePivot("Hold", ladderRoot, new Vector3(0f, height, 0f));
            for (int side = 0; side < 2; side++)
            {
                float x = (side == 0 ? -0.5f : 0.5f) * LadderRailGap;
                Renderer arm = CreateBox("Arm", pair, new Vector3(x, 0f, 0.5f * LadderOffWall),
                                         new Vector3(0.03f, 0.03f, LadderOffWall),
                                         LadderLime, 0.4f, 0f, LadderSteel);
                Paint(arm, LadderLime, 0.4f, 0f, LadderSteel, LadderFx);
            }
            return pair.gameObject;
        }

        /// <summary>
        /// Runs the ladder out to its length while the player is on it, and
        /// back in afterwards. Presentation only.
        /// </summary>
        private void UpdateLadderModel()
        {
            float length = ladderUp ? ladderTop + LadderHandhold : 0f;
            if (ladderRoot == null || ladderOut == length) return;

            ladderOut = Mathf.MoveTowards(ladderOut, length,
                                          (ladderUp ? LadderRunOut : LadderRunIn) * Time.deltaTime);
            bool shown = ladderOut > 0.01f;
            if (ladderRoot.gameObject.activeSelf != shown) ladderRoot.gameObject.SetActive(shown);
            if (!shown) return;

            for (int side = 0; side < 2; side++)
            {
                Transform rail = ladderRails[side];
                Vector3 middle = rail.localPosition;
                Vector3 size = rail.localScale;
                middle.y = 0.5f * ladderOut;
                size.y = ladderOut;
                rail.localPosition = middle;
                rail.localScale = size;

                Vector3 end = ladderCaps[side].localPosition;
                end.y = ladderOut;
                ladderCaps[side].localPosition = end;
            }

            // Only what the rails have reached. Parts are made the first
            // time the ladder gets that long and switched on and off after.
            int rungs = Mathf.Max(0, Mathf.FloorToInt((ladderOut - 0.1f) / LadderRungSpacing));
            while (ladderRungs.Count < rungs)
                ladderRungs.Add(CreateLadderRung(ladderRungs.Count));
            for (int i = Mathf.Min(rungs, ladderRungsShown); i < Mathf.Max(rungs, ladderRungsShown); i++)
                ladderRungs[i].SetActive(i < rungs);
            ladderRungsShown = rungs;

            int brackets = rungs / LadderBracketEvery;
            while (ladderBrackets.Count < brackets)
                ladderBrackets.Add(CreateLadderBracket(ladderBrackets.Count));
            for (int i = Mathf.Min(brackets, ladderBracketsShown); i < Mathf.Max(brackets, ladderBracketsShown); i++)
                ladderBrackets[i].SetActive(i < brackets);
            ladderBracketsShown = brackets;
        }
    }
}
