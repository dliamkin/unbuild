using System.Collections.Generic;
using UnityEngine;

namespace NeonCity
{
    /// <summary>What the patrol is doing about the player.</summary>
    public enum NeonHuntState
    {
        None,

        /// <summary>The cars are still on their way.</summary>
        Inbound,

        /// <summary>Nobody sees the player, but the trail is fresh enough to follow.</summary>
        Tracking,

        Spotted,

        /// <summary>The trail has gone cold. The countdown to giving up is running.</summary>
        Searching
    }

    // The hunt. Patrol cars keep to the streets. Where a car cannot follow, its
    // officer gets out and runs down the trail the player left. Dumpsters in
    // the alleys are somewhere to wait until the patrol gives up.
    public sealed partial class NeonCityGame
    {
        private const float HuntExitTime = 12f;

        // Being seen is not being caught. The lock only fills while a pursuer
        // is close enough to lay hands on the player.
        private const float ArrivalRange = 50f;
        private const float CarSightRange = 60f;
        private const float OfficerSightRange = 45f;
        private const float CarGrabRange = 7.5f;
        private const float CarGrabTime = 0.9f;
        private const float OfficerGrabRange = 1.8f;
        private const float OfficerGrabTime = 0.45f;
        private const float HideGrabRange = 2.6f;
        private const float HideGrabTime = 0.6f;
        private const float LockDrain = 1.2f;

        // Giving up is not being gone. Until the officers are back in their
        // cars and the cars have driven off, they all keep their eyes open.
        private const float RecognitionTime = 0.5f;     // a second look, then the hunt is on again
        private const float LeavingRange = 70f;         // further off than this nobody is about any more

        private readonly List<PatrolCar> patrolCars = new List<PatrolCar>();
        private NeonHuntState huntState;
        private Vector2 knownPosition;
        private float sinceSeen;        // since anyone knew where the player was
        private float sinceSighted;     // since a pursuer had the player in sight
        private bool onScene;           // a car has reached the place it was called to
        private float lostTime;         // how long the patrol has had nothing to go on
        private int leadCar = -1;
        private int flankSide = -1;
        private int pursuerEyes;
        private bool patrolNear;        // the hunt is off, but somebody of it is still about
        private float recognition;      // how long they have had the player in sight since

        /// <summary>How many people have the player in sight: citizens and patrol.</summary>
        public int EyesOnPlayer => activeWatcherCount + pursuerEyes;

        public NeonHuntState HuntState => hunted ? huntState : NeonHuntState.None;

        /// <summary>
        /// The hunt has been called off, but its cars or officers are still
        /// near. Seen by one of them now, the player is hunted again.
        /// </summary>
        public bool PatrolLeaving => !hunted && patrolNear;

        /// <summary>The player is inside a dumpster.</summary>
        public bool Hidden => hiding;

        /// <summary>The patrol knows which dumpster the player is in.</summary>
        public bool HideCompromised => hiding && hideCompromised;

        /// <summary>A dumpster is under the crosshair, close enough to climb into.</summary>
        public bool AimingAtDumpster => targetDumpster >= 0;

        /// <summary>Inside a dumpster, or on the way in or out of one.</summary>
        private bool Climbing => hideDumpster >= 0;

        private void CreateHunt()
        {
            CreateStreetGrid();
            CreateDumpsters();
        }

        // ---- Trail -------------------------------------------------------
        // The player drops a crumb every few steps. Officers on foot run from
        // crumb to crumb, so they take the way the player took and can never
        // cut through a wall. The patrol knows the trail up to the moment it
        // went cold.

        private const int TrailCapacity = 2048;     // a power of two
        private const float TrailSpacing = 0.6f;

        private readonly Vector2[] trail = new Vector2[TrailCapacity];
        private int trailCount;         // crumbs dropped so far; older ones are overwritten
        private int trailKnown;         // the patrol knows every crumb before this one
        private int trailStreet = -1;   // the newest known crumb that lies on a street

        private Vector2 Crumb(int index) => trail[index & (TrailCapacity - 1)];
        private int OldestCrumb => Mathf.Max(0, trailCount - TrailCapacity);

        private void ResetTrail()
        {
            trailCount = 0;
            trailKnown = 0;
            trailStreet = -1;
            foreach (PatrolCar car in patrolCars)
                car.Officer.Crumb = 0;
        }

        private void RecordTrail()
        {
            if (hiding) return;

            Vector2 position = new Vector2(playerPosition.x, playerPosition.z);
            if (trailCount > 0)
            {
                float moved = (position - Crumb(trailCount - 1)).sqrMagnitude;
                if (moved < TrailSpacing * TrailSpacing) return;
                // Further than anyone steps: the player was put somewhere else.
                if (moved > 6f * 6f) ResetTrail();
            }
            trail[trailCount & (TrailCapacity - 1)] = position;
            trailCount++;
        }

        /// <summary>Lets the patrol know the trail up to where the player is now.</summary>
        private void LearnTrail()
        {
            trailKnown = Mathf.Max(trailKnown, OldestCrumb);
            while (trailKnown < trailCount)
            {
                if (!world.IsOffRoad(Crumb(trailKnown))) trailStreet = trailKnown;
                trailKnown++;
            }
        }

        // ---- Streets -----------------------------------------------------
        // Streets run along every multiple of the block pitch and meet at
        // crossings. Cars drive on the right, one lane out from the centre
        // line, and a route is a chain of straights and bends on those lanes.

        private const float BuildingLine = 8f;      // from a street's centre to its blocks
        private const float LaneOffset = 2f;
        private const float RightTurnRadius = 4f;
        private const float LeftTurnRadius = 6f;
        private const float UTurnCost = 40f;
        private const float OpenRoad = 100f;        // speed cap of a straight: none

        private const float CruiseSpeed = 13f;
        private const float PursuitSpeed = 17f;
        private const float LeaveSpeed = 11f;
        private const float UTurnSpeed = 3.5f;
        private const float CarAccel = 9f;
        private const float CarBrake = 14f;
        private const float CarHardBrake = 31f;     // when something turns up right in front
        private const float CornerGrip = 9f;        // sideways, m/s²
        private const float CarStopGap = 5f;
        private const float CarSpacing = 6.5f;

        private const int StartAhead = -1;
        private const int StartUTurn = -2;
        private const int StartNone = -3;

        private static readonly Vector2[] StreetDirs =
        {
            new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(-1f, 0f), new Vector2(0f, -1f)
        };

        /// <summary>A straight or a bend of a route.</summary>
        private struct PathPiece
        {
            public Vector2 Start;       // of a straight; the centre of a bend
            public Vector2 End;
            public float Radius;        // 0 for a straight
            public float StartAngle;
            public float Sweep;         // radians, positive turns left
            public float Length;
            public float SpeedCap;
        }

        /// <summary>A place on a street: which street, and how far along it.</summary>
        private struct StreetGoal
        {
            public int Axis;            // 0 runs along x, 1 along z
            public int Line;
            public float Along;
        }

        private int streetNodes;
        private float streetPitch;
        private float streetHalf;
        private float planSpeed;
        private float planAheadRoom;
        private float planBackRoom;
        private float[] routeCost;
        private int[] routeFrom;
        private bool[] routeDone;
        private readonly List<int> routeStates = new List<int>(64);
        private List<PathPiece> planScratch = new List<PathPiece>(32);

        private void CreateStreetGrid()
        {
            streetPitch = config.BlockPitch;
            streetHalf = world.StreetLimit;
            streetNodes = Mathf.RoundToInt(2f * streetHalf / streetPitch) + 1;

            int states = streetNodes * streetNodes * 4;
            routeCost = new float[states];
            routeFrom = new int[states];
            routeDone = new bool[states];
        }

        private static Vector2 RightOf(Vector2 direction) => new Vector2(direction.y, -direction.x);

        private static int HeadingIndex(Vector2 direction)
        {
            if (Mathf.Abs(direction.x) > Mathf.Abs(direction.y)) return direction.x > 0f ? 0 : 2;
            return direction.y > 0f ? 1 : 3;
        }

        private float LineCoordinate(int index) => index * streetPitch - streetHalf;
        private Vector2 NodePoint(int ix, int iz) => new Vector2(LineCoordinate(ix), LineCoordinate(iz));
        private int RouteState(int ix, int iz, int heading) => (iz * streetNodes + ix) * 4 + heading;
        private bool IsNode(int ix, int iz) => ix >= 0 && iz >= 0 && ix < streetNodes && iz < streetNodes;

        private StreetGoal ProjectToStreet(Vector2 point)
        {
            int lineZ = Mathf.Clamp(Mathf.RoundToInt((point.y + streetHalf) / streetPitch), 0, streetNodes - 1);
            int lineX = Mathf.Clamp(Mathf.RoundToInt((point.x + streetHalf) / streetPitch), 0, streetNodes - 1);
            StreetGoal goal;
            if (Mathf.Abs(point.y - LineCoordinate(lineZ)) <= Mathf.Abs(point.x - LineCoordinate(lineX)))
            {
                goal.Axis = 0;
                goal.Line = lineZ;
                goal.Along = Mathf.Clamp(point.x, -streetHalf, streetHalf);
            }
            else
            {
                goal.Axis = 1;
                goal.Line = lineX;
                goal.Along = Mathf.Clamp(point.y, -streetHalf, streetHalf);
            }
            return goal;
        }

        /// <summary>The goal's point on the centre line of its street.</summary>
        private Vector2 StreetPoint(StreetGoal goal)
        {
            return goal.Axis == 0
                ? new Vector2(goal.Along, LineCoordinate(goal.Line))
                : new Vector2(LineCoordinate(goal.Line), goal.Along);
        }

        private static float TurnCost(int from, int to)
        {
            int turn = (to - from + 4) & 3;
            return turn == 0 ? 0f : turn == 2 ? 70f : 10f;
        }

        /// <summary>
        /// Stopping in the lane on the far side of the street from whoever the
        /// car is after costs a little, so it pulls up on their side.
        /// </summary>
        private float SideCost(StreetGoal goal, int heading, Vector2 hint, bool useHint)
        {
            if (!useHint) return 0f;
            float side = Vector2.Dot(hint - StreetPoint(goal), RightOf(StreetDirs[heading]));
            return side < -1f ? 12f : 0f;
        }

        private static float BrakeRun(float speed, float cap)
        {
            return Mathf.Max(0f, (speed * speed - cap * cap) / (2f * CarBrake));
        }

        /// <summary>
        /// Whether a route may turn at the first crossing it comes to. A bend
        /// starts a few metres before its crossing, and the car has to be able
        /// to slow down for it by then. Later crossings are always far enough.
        /// </summary>
        private bool CanTurn(int state, int outHeading)
        {
            int origin = routeFrom[state];
            if (origin != StartAhead && origin != StartUTurn) return true;

            int turn = (outHeading - (state & 3) + 4) & 3;
            if (turn == 0) return true;

            float room = origin == StartAhead ? planAheadRoom : planBackRoom;
            float speed = origin == StartAhead ? planSpeed : UTurnSpeed;
            float cap = turn == 2 ? UTurnSpeed
                : Mathf.Sqrt(CornerGrip * (turn == 1 ? LeftTurnRadius : RightTurnRadius));
            float lead = turn == 2 ? 0f
                : turn == 1 ? LeftTurnRadius - LaneOffset
                : RightTurnRadius + LaneOffset;
            // The bend has to start ahead of the car. Arriving a touch fast is
            // allowed: a car already braking for this very bend sits on that edge.
            float spare = room - lead;
            return spare >= -0.01f && spare + 0.75f >= BrakeRun(speed, cap);
        }

        private static void EvaluatePiece(in PathPiece piece, float along,
                                          out Vector2 position, out Vector2 tangent)
        {
            if (piece.Radius <= 0f)
            {
                tangent = (piece.End - piece.Start) / piece.Length;
                position = piece.Start + tangent * along;
                return;
            }

            float angle = piece.StartAngle + piece.Sweep * (along / piece.Length);
            Vector2 radial = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            position = piece.Start + radial * piece.Radius;
            tangent = piece.Sweep > 0f
                ? new Vector2(-radial.y, radial.x)
                : new Vector2(radial.y, -radial.x);
        }

        private static void AddStraight(List<PathPiece> path, ref Vector2 position, Vector2 to,
                                        Vector2 heading)
        {
            Vector2 delta = to - position;
            float length = delta.magnitude;
            // Nothing to drive, or the point is already behind: carry on from here.
            if (length < 0.05f || Vector2.Dot(delta, heading) <= 0f) return;

            path.Add(new PathPiece
            {
                Start = position,
                End = to,
                Length = length,
                SpeedCap = OpenRoad
            });
            position = to;
        }

        /// <param name="toward">Unit direction from the start of the bend to its centre.</param>
        private static void AddBend(List<PathPiece> path, ref Vector2 position, Vector2 toward,
                                    float radius, float sweep, float speedCap)
        {
            Vector2 centre = position + toward * radius;
            float startAngle = Mathf.Atan2(-toward.y, -toward.x);
            float endAngle = startAngle + sweep;
            path.Add(new PathPiece
            {
                Start = centre,
                Radius = radius,
                StartAngle = startAngle,
                Sweep = sweep,
                Length = Mathf.Abs(sweep) * radius,
                SpeedCap = speedCap
            });
            position = centre + new Vector2(Mathf.Cos(endAngle), Mathf.Sin(endAngle)) * radius;
        }

        /// <summary>Half a circle to the left, into the lane going the other way.</summary>
        private static void AddUTurn(List<PathPiece> path, ref Vector2 position, ref int heading)
        {
            Vector2 left = -RightOf(StreetDirs[heading]);
            AddBend(path, ref position, left, LaneOffset, Mathf.PI, UTurnSpeed);
            heading = (heading + 2) & 3;
        }

        /// <summary>
        /// Appends the drive from a pose on a lane to the lane point beside the
        /// goal. The cheapest way over the street grid wins: distance, plus a
        /// little for every turn and a lot for turning round.
        /// </summary>
        private void PlanRoute(List<PathPiece> path, Vector2 position, int heading, float speed,
                               StreetGoal goal, Vector2 hint, bool useHint)
        {
            Vector2 forward = StreetDirs[heading];
            int axis = heading & 1;
            float sign = heading < 2 ? 1f : -1f;
            Vector2 centreLine = position - RightOf(forward) * LaneOffset;
            float along = axis == 0 ? position.x : position.y;
            int line = Mathf.Clamp(
                Mathf.RoundToInt(((axis == 0 ? centreLine.y : centreLine.x) + streetHalf) / streetPitch),
                0, streetNodes - 1);

            int goalHeading = goal.Axis;
            int best = StartNone;
            int bestHeading = heading;
            float bestCost = float.PositiveInfinity;

            // Turning round where it stands takes room to slow down in first.
            float run = Mathf.Min(BrakeRun(speed, UTurnSpeed),
                                  Mathf.Max(0f, streetHalf - sign * along));
            float turnAlong = along + sign * run;

            // On the goal's own street the answer is straight on, or round and back.
            if (axis == goal.Axis && line == goal.Line)
            {
                float delta = (goal.Along - along) * sign;
                if (delta > 0f)
                {
                    Vector2 point = StreetPoint(goal) + RightOf(forward) * LaneOffset;
                    AddStraight(path, ref position, point, forward);
                    return;
                }
                bestCost = 2f * run - delta + UTurnCost +
                           SideCost(goal, (heading + 2) & 3, hint, useHint);
                best = StartUTurn;
                bestHeading = (heading + 2) & 3;
            }

            for (int i = 0; i < routeCost.Length; i++)
            {
                routeCost[i] = float.PositiveInfinity;
                routeFrom[i] = StartNone;
                routeDone[i] = false;
            }

            // The first crossing ahead, and the first one after turning round.
            const float margin = 0.001f;
            float u = (along + streetHalf) / streetPitch;
            float v = (turnAlong + streetHalf) / streetPitch;
            int aheadIndex = sign > 0f ? Mathf.CeilToInt(u + margin) : Mathf.FloorToInt(u - margin);
            int behindIndex = sign > 0f ? Mathf.FloorToInt(v - margin) : Mathf.CeilToInt(v + margin);
            planSpeed = speed;
            if (aheadIndex >= 0 && aheadIndex < streetNodes)
            {
                int state = axis == 0 ? RouteState(aheadIndex, line, heading)
                                      : RouteState(line, aheadIndex, heading);
                planAheadRoom = Mathf.Abs(LineCoordinate(aheadIndex) - along);
                routeCost[state] = planAheadRoom;
                routeFrom[state] = StartAhead;
            }
            if (behindIndex >= 0 && behindIndex < streetNodes)
            {
                int back = (heading + 2) & 3;
                int state = axis == 0 ? RouteState(behindIndex, line, back)
                                      : RouteState(line, behindIndex, back);
                planBackRoom = Mathf.Abs(LineCoordinate(behindIndex) - turnAlong);
                routeCost[state] = run + planBackRoom + UTurnCost;
                routeFrom[state] = StartUTurn;
            }

            // Few enough states that the nearest open one is found by looking.
            while (true)
            {
                int current = -1;
                float currentCost = float.PositiveInfinity;
                for (int i = 0; i < routeCost.Length; i++)
                {
                    if (!routeDone[i] && routeCost[i] < currentCost)
                    {
                        currentCost = routeCost[i];
                        current = i;
                    }
                }
                if (current < 0) break;
                routeDone[current] = true;

                int node = current >> 2;
                int inHeading = current & 3;
                int ix = node % streetNodes;
                int iz = node / streetNodes;
                for (int outHeading = 0; outHeading < 4; outHeading++)
                {
                    int nx = ix + (int)StreetDirs[outHeading].x;
                    int nz = iz + (int)StreetDirs[outHeading].y;
                    if (!IsNode(nx, nz) || !CanTurn(current, outHeading)) continue;

                    // The ring road is the long way round.
                    bool ring = (outHeading & 1) == 0
                        ? iz == 0 || iz == streetNodes - 1
                        : ix == 0 || ix == streetNodes - 1;
                    float cost = currentCost + streetPitch + TurnCost(inHeading, outHeading) +
                                 (ring ? 20f : 0f);
                    int next = RouteState(nx, nz, outHeading);
                    if (cost < routeCost[next])
                    {
                        routeCost[next] = cost;
                        routeFrom[next] = current;
                    }
                }
            }

            // The goal lies between two crossings and can be reached from either.
            int first = Mathf.Clamp(Mathf.FloorToInt((goal.Along + streetHalf) / streetPitch),
                                    0, streetNodes - 2);
            float offset = goal.Along + streetHalf - first * streetPitch;
            int ax = goal.Axis == 0 ? first : goal.Line;
            int az = goal.Axis == 0 ? goal.Line : first;
            int bx = ax + (goal.Axis == 0 ? 1 : 0);
            int bz = az + (goal.Axis == 0 ? 0 : 1);
            int backHeading = goalHeading + 2;
            float sideForward = SideCost(goal, goalHeading, hint, useHint);
            float sideBack = SideCost(goal, backHeading, hint, useHint);
            for (int h = 0; h < 4; h++)
            {
                int near = RouteState(ax, az, h);
                float cost = routeCost[near] + TurnCost(h, goalHeading) + offset + sideForward;
                if (cost < bestCost && CanTurn(near, goalHeading))
                {
                    bestCost = cost;
                    best = near;
                    bestHeading = goalHeading;
                }

                int far = RouteState(bx, bz, h);
                cost = routeCost[far] + TurnCost(h, backHeading) + (streetPitch - offset) + sideBack;
                if (cost < bestCost && CanTurn(far, backHeading))
                {
                    bestCost = cost;
                    best = far;
                    bestHeading = backHeading;
                }
            }
            if (best == StartNone) return;

            // Walk the chain back to the start, then lay the pieces front to back.
            routeStates.Clear();
            int start = best;
            while (start >= 0)
            {
                routeStates.Add(start);
                start = routeFrom[start];
            }

            if (start == StartUTurn)
            {
                AddStraight(path, ref position, position + forward * run, forward);
                AddUTurn(path, ref position, ref heading);
            }
            for (int k = routeStates.Count - 1; k >= 0; k--)
            {
                int state = routeStates[k];
                int node = state >> 2;
                int inHeading = state & 3;
                int outHeading = k > 0 ? routeStates[k - 1] & 3 : bestHeading;
                if (outHeading == inHeading) continue;

                Vector2 nodePoint = NodePoint(node % streetNodes, node / streetNodes);
                Vector2 into = StreetDirs[inHeading];
                Vector2 outOf = StreetDirs[outHeading];
                if (outHeading == ((inHeading + 2) & 3))
                {
                    Vector2 turnAt = nodePoint + RightOf(into) * LaneOffset;
                    AddStraight(path, ref position, turnAt, into);
                    position = turnAt;
                    AddUTurn(path, ref position, ref heading);
                    continue;
                }

                // A bend that leaves one lane and joins the other without a kink.
                // Right turns are tight enough to stay off the kerb on the inside.
                bool left = into.x * outOf.y - into.y * outOf.x > 0f;
                float radius = left ? LeftTurnRadius : RightTurnRadius;
                Vector2 corner = nodePoint + (RightOf(into) + RightOf(outOf)) * LaneOffset;
                Vector2 bendAt = corner - into * radius;
                AddStraight(path, ref position, bendAt, into);
                // Exactly there, so the bend comes out on the lane it is meant for.
                position = bendAt;
                AddBend(path, ref position, outOf, radius, left ? Mathf.PI * 0.5f : -Mathf.PI * 0.5f,
                        Mathf.Sqrt(CornerGrip * radius));
                heading = outHeading;
            }

            Vector2 goalPoint = StreetPoint(goal) + RightOf(StreetDirs[heading]) * LaneOffset;
            AddStraight(path, ref position, goalPoint, StreetDirs[heading]);
        }

        // ---- Patrol cars -------------------------------------------------

        // Width of the red / blue cross-fade as a fraction of the pulse: 40 ms.
        private const float StrobeFade = 0.24f;
        private const float StrobeIntensity = 20f;
        private const float StrobeRange = 22f;
        private const float HeadlightIntensity = 5f;
        private const float HeadlightRange = 12f;

        // Brightness of a roof lamp's lens, off and lit. Kept low enough that
        // the lit lamp stays its own colour instead of bleaching to white.
        private const float LensOff = 0.1f;
        private const float LensLit = 1.1f;

        // Purer than the red and blue of the rest of the game, for the same reason.
        private static readonly Color StrobeRed = new Color(1f, 0.03f, 0.05f);
        private static readonly Color StrobeBlue = new Color(0.03f, 0.12f, 1f);
        private static readonly Color HeadlightWhite = new Color(1f, 0.92f, 0.78f);
        private static readonly Vector3 StrobeMount = new Vector3(0f, 2f, -0.2f);
        private static readonly Vector3 HeadlightPool = new Vector3(0f, 0.8f, 6f);

        private static readonly Vector4 CarPaint = new Vector4(0.030f, 0.033f, 0.040f, 0.85f);
        private static readonly Vector4 CarGlass = new Vector4(0.010f, 0.012f, 0.016f, 0.95f);
        private static readonly Vector4 CarRubber = new Vector4(0.014f, 0.014f, 0.015f, 0.25f);
        private static readonly Vector4 CarLens = new Vector4(0.02f, 0.02f, 0.02f, 0.9f);

        private sealed class PatrolCar
        {
            public Transform Root;
            public Renderer RedLight;
            public Renderer BlueLight;
            public Renderer[] TailLights;
            public Officer Officer;

            public Vector2 Position;
            public Vector2 Forward = Vector2.up;
            public float Speed;
            public bool Sees;
            public bool Arrived;
            public float ParkedTime;

            // Once the hunt is over the car collects its officer and drives off.
            public bool Leaving;
            public bool LeavePlanned;
            public float LeaveTime;

            // The route, and how far along it the car is.
            public List<PathPiece> Path = new List<PathPiece>(32);
            public int Piece;
            public float Along;
            public Vector2 PlannedGoal;
            public float StopGap;
            public float ReplanTimer;

            // Presentation only.
            public bool Braking;
            public int TailLook = -1;
            public float Strobe = 1f;
        }

        private void BeginHunt()
        {
            hunted = true;
            spotted = false;
            lockMeter = 0f;
            huntExitTimer = HuntExitTime;
            huntState = NeonHuntState.Inbound;

            // Whoever called it in said where the player is.
            Vector2 player = new Vector2(playerPosition.x, playerPosition.z);
            knownPosition = player;
            sinceSeen = 0f;
            sinceSighted = float.PositiveInfinity;
            onScene = false;
            lostTime = 0f;
            leadCar = -1;
            trailStreet = -1;
            trailKnown = OldestCrumb;
            LearnTrail();

            // Cars still driving off from the last hunt turn round.
            foreach (PatrolCar car in patrolCars)
            {
                car.Leaving = false;
                car.LeavePlanned = false;
                car.Arrived = false;
                car.ReplanTimer = 0f;
                if (car.Officer.State == OfficerState.Return)
                {
                    ResumeChase(car.Officer);
                    AcquireTrail(car.Officer);
                }
            }
            while (patrolCars.Count < 2)
                SpawnPatrol(player);
            SaveSoon();
        }

        /// <summary>
        /// Puts a car on a crossing some way off: out of sight if there is such
        /// a crossing, and not where another car already is.
        /// </summary>
        private void SpawnPatrol(Vector2 player)
        {
            int bestX = streetNodes / 2;
            int bestZ = streetNodes / 2;
            float bestScore = float.NegativeInfinity;
            for (int iz = 1; iz < streetNodes - 1; iz++)
            {
                for (int ix = 1; ix < streetNodes - 1; ix++)
                {
                    Vector2 node = NodePoint(ix, iz);
                    float distance = Vector2.Distance(node, player);
                    float score = (float)random.NextDouble();
                    if (distance < 90f) score -= (90f - distance) * 0.5f;
                    else if (distance > 170f) score -= (distance - 170f) * 0.1f;
                    else if (world.IsSegmentBlocked(node, player)) score += 2f;
                    foreach (PatrolCar other in patrolCars)
                    {
                        if (Vector2.Distance(other.Position, node) < 70f) score -= 4f;
                    }
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestX = ix;
                        bestZ = iz;
                    }
                }
            }

            Vector2 spawn = NodePoint(bestX, bestZ);
            int heading = HeadingIndex(player - spawn);
            Vector2 forward = StreetDirs[heading];
            PatrolCar car = CreatePatrol(spawn + RightOf(forward) * LaneOffset, forward);
            car.Officer = CreateOfficer();
            patrolCars.Add(car);
        }

        private PatrolCar CreatePatrol(Vector2 position, Vector2 forward)
        {
            // Local +Z is the car's forward.
            Transform root = new GameObject("Patrol Car").transform;
            root.SetParent(transform, false);
            root.SetPositionAndRotation(
                new Vector3(position.x, 0f, position.y),
                Quaternion.LookRotation(new Vector3(forward.x, 0f, forward.y), Vector3.up));

            // Shell: sills, shoulder line and cabin.
            CreateBox("Body", root, new Vector3(0f, 0.53f, 0f),
                      new Vector3(2f, 0.62f, 4.6f), White, 1f, 0f, CarPaint);
            CreateBox("Shoulder", root, new Vector3(0f, 0.95f, -0.05f),
                      new Vector3(1.92f, 0.22f, 4.36f), White, 0.5f, 0f, CarPaint);
            CreateBox("Cabin", root, new Vector3(0f, 1.4f, -0.2f),
                      new Vector3(1.8f, 0.7f, 2.4f), White, 1f, 0f, CarPaint);

            // Glass stands a little proud of the cabin so it does not fight it for depth.
            Color glassTint = PoliceBlue * 0.6f;
            CreateBox("Windscreen", root, new Vector3(0f, 1.42f, 1f),
                      new Vector3(1.62f, 0.5f, 0.05f), glassTint, 0.5f, 0.02f, CarGlass);
            CreateBox("Rear Window", root, new Vector3(0f, 1.42f, -1.4f),
                      new Vector3(1.62f, 0.5f, 0.05f), glassTint, 0.5f, 0.02f, CarGlass);
            for (int side = -1; side <= 1; side += 2)
            {
                CreateBox("Side Window", root, new Vector3(0.9f * side, 1.44f, -0.2f),
                          new Vector3(0.05f, 0.46f, 2f), glassTint, 0.5f, 0.02f, CarGlass);
                CreateBox("Stripe", root, new Vector3(1.005f * side, 0.72f, 0f),
                          new Vector3(0.02f, 0.1f, 3.3f), PoliceBlue, 0f, 1.6f, CarLens);
                CreateBox("Headlight", root, new Vector3(0.65f * side, 0.62f, 2.31f),
                          new Vector3(0.4f, 0.14f, 0.04f), HeadlightWhite, 0f, 6f, CarLens);
                CreateBox("Push Bar", root, new Vector3(0.38f * side, 0.6f, 2.4f),
                          new Vector3(0.07f, 0.5f, 0.06f), White, 0.3f, 0f, CarRubber);
                for (int end = -1; end <= 1; end += 2)
                {
                    CreateBox("Wheel", root, new Vector3(0.95f * side, 0.32f, 1.45f * end),
                              new Vector3(0.22f, 0.64f, 0.64f), White, 0f, 0f, CarRubber);
                }
            }
            CreateBox("Front Bumper", root, new Vector3(0f, 0.36f, 2.34f),
                      new Vector3(1.84f, 0.26f, 0.12f), White, 0.3f, 0f, CarRubber);
            CreateBox("Rear Bumper", root, new Vector3(0f, 0.36f, -2.34f),
                      new Vector3(1.9f, 0.22f, 0.1f), White, 0.3f, 0f, CarRubber);
            CreateBox("Grille", root, new Vector3(0f, 0.62f, 2.305f),
                      new Vector3(0.74f, 0.14f, 0.03f), White, 0.3f, 0f, CarRubber);
            CreateBox("Antenna", root, new Vector3(-0.62f, 2.05f, -1.15f),
                      new Vector3(0.025f, 0.6f, 0.025f), White, 0.4f, 0f, CarRubber);

            Renderer[] tailLights =
            {
                CreateBox("Tail Light L", root, new Vector3(-0.7f, 0.7f, -2.31f),
                          new Vector3(0.35f, 0.1f, 0.04f), Red, 0f, 2.5f, CarLens),
                CreateBox("Tail Light R", root, new Vector3(0.7f, 0.7f, -2.31f),
                          new Vector3(0.35f, 0.1f, 0.04f), Red, 0f, 2.5f, CarLens)
            };

            // Roof bar: red on the driver's side, blue on the other.
            CreateBox("Light Bar", root, new Vector3(0f, 1.79f, -0.2f),
                      new Vector3(1.5f, 0.08f, 0.46f), White, 0.3f, 0f, CarRubber);
            CreateBox("Bar Centre", root, new Vector3(0f, 1.9f, -0.2f),
                      new Vector3(0.26f, 0.13f, 0.3f), White, 0.4f, 0.3f, CarLens);
            Renderer red = CreateBox("Red Light", root, new Vector3(-0.46f, 1.91f, -0.2f),
                                     new Vector3(0.56f, 0.16f, 0.38f), StrobeRed, 1f, LensOff, CarLens);
            Renderer blue = CreateBox("Blue Light", root, new Vector3(0.46f, 1.91f, -0.2f),
                                      new Vector3(0.56f, 0.16f, 0.38f), StrobeBlue, 1f, LensOff, CarLens);

            return new PatrolCar
            {
                Root = root,
                RedLight = red,
                BlueLight = blue,
                Position = position,
                Forward = forward,
                PlannedGoal = position,
                TailLights = tailLights
            };
        }

        /// <summary>Corner of the block the point is in or nearest to, and the opposite one.</summary>
        private void BlockBounds(Vector2 point, out Vector2 min, out Vector2 max)
        {
            float span = streetPitch - 2f * BuildingLine;
            min = new Vector2(
                Mathf.Floor((point.x - BuildingLine) / streetPitch) * streetPitch + BuildingLine,
                Mathf.Floor((point.y - BuildingLine) / streetPitch) * streetPitch + BuildingLine);
            max = min + new Vector2(span, span);
        }

        /// <summary>
        /// Where the player left the street, as far as the patrol knows: the last
        /// crumb on the pavement of the block they are in, or failing that the
        /// nearest side of it.
        /// </summary>
        private Vector2 EntryPoint()
        {
            BlockBounds(knownPosition, out Vector2 min, out Vector2 max);
            if (trailStreet >= OldestCrumb && trailStreet < trailKnown)
            {
                Vector2 crumb = Crumb(trailStreet);
                float dx = Mathf.Max(Mathf.Max(min.x - crumb.x, crumb.x - max.x), 0f);
                float dz = Mathf.Max(Mathf.Max(min.y - crumb.y, crumb.y - max.y), 0f);
                if (dx * dx + dz * dz < 9f * 9f) return crumb;
            }

            float west = knownPosition.x - min.x;
            float east = max.x - knownPosition.x;
            float south = knownPosition.y - min.y;
            float north = max.y - knownPosition.y;
            float nearest = Mathf.Min(Mathf.Min(west, east), Mathf.Min(south, north));
            if (nearest == west) return new Vector2(min.x - 2f, knownPosition.y);
            if (nearest == east) return new Vector2(max.x + 2f, knownPosition.y);
            if (nearest == south) return new Vector2(knownPosition.x, min.y - 2f);
            return new Vector2(knownPosition.x, max.y + 2f);
        }

        /// <summary>
        /// Another side of the player's block with a clear run from the pavement
        /// to them: where the second car goes to cut them off.
        /// </summary>
        private bool FindFlank(Vector2 entry, out Vector2 flank)
        {
            BlockBounds(knownPosition, out Vector2 min, out Vector2 max);
            int entrySide = entry.x < min.x ? 0 : entry.x > max.x ? 1 : entry.y < min.y ? 2 : 3;

            flank = entry;
            int chosen = -1;
            float best = float.PositiveInfinity;
            for (int side = 0; side < 4; side++)
            {
                if (side == entrySide) continue;
                Vector2 pavement =
                    side == 0 ? new Vector2(min.x - 2f, knownPosition.y)
                    : side == 1 ? new Vector2(max.x + 2f, knownPosition.y)
                    : side == 2 ? new Vector2(knownPosition.x, min.y - 2f)
                    : new Vector2(knownPosition.x, max.y + 2f);
                // The side already chosen is kept unless another is clearly
                // nearer: a car that changes its mind at every corner gets nowhere.
                float distance = Vector2.Distance(pavement, knownPosition) - (side == flankSide ? 12f : 0f);
                if (distance >= best || world.IsWalkBlocked(pavement, knownPosition, OfficerClearance))
                    continue;
                best = distance;
                flank = pavement;
                chosen = side;
            }
            flankSide = chosen;
            return chosen >= 0;
        }

        /// <summary>Where this car should be heading, and how far short of it to stop.</summary>
        private void ChooseGoal(int index, out Vector2 goal, out float stopGap)
        {
            PatrolCar car = patrolCars[index];
            if (car.Leaving)
            {
                // Anywhere that is not here.
                Vector2 away = car.Position - new Vector2(playerPosition.x, playerPosition.z);
                if (away.sqrMagnitude < 1f) away = car.Forward;
                float reach = streetHalf - streetPitch;
                goal = car.Position + away.normalized * 220f;
                goal.x = Mathf.Clamp(goal.x, -reach, reach);
                goal.y = Mathf.Clamp(goal.y, -reach, reach);
                stopGap = 0f;
                return;
            }

            if (!world.IsOffRoad(knownPosition))
            {
                leadCar = -1;
                flankSide = -1;
                goal = knownPosition;
                stopGap = CarStopGap;
                return;
            }

            // The player is where no car can go. One car pulls up where they
            // left the street; the other looks for a side to cut them off from.
            Vector2 entry = EntryPoint();
            if (leadCar < 0 || leadCar >= patrolCars.Count)
            {
                float nearest = float.PositiveInfinity;
                for (int i = 0; i < patrolCars.Count; i++)
                {
                    float distance = Vector2.Distance(patrolCars[i].Position, entry);
                    if (patrolCars[i].Leaving || distance >= nearest) continue;
                    nearest = distance;
                    leadCar = i;
                }
            }
            goal = entry;
            stopGap = 0.5f;
            if (index != leadCar && FindFlank(entry, out Vector2 flank)) goal = flank;
        }

        private void Replan(PatrolCar car, Vector2 goal, float stopGap)
        {
            planScratch.Clear();
            Vector2 position = car.Position;
            Vector2 tangent = car.Forward;
            float speed = car.Speed;
            float along = 0f;
            if (car.Piece < car.Path.Count && car.Path[car.Piece].Radius > 0f)
            {
                // Finish the bend the car is in. The new route starts where it ends.
                PathPiece bend = car.Path[car.Piece];
                planScratch.Add(bend);
                along = car.Along;
                speed = Mathf.Min(speed, bend.SpeedCap);
                EvaluatePiece(bend, bend.Length, out position, out tangent);
            }
            PlanRoute(planScratch, position, HeadingIndex(tangent), speed, ProjectToStreet(goal),
                      goal, true);

            // A goal that turns up right in front of a moving car cannot be
            // stopped at. The route runs on for as long as the brakes need.
            float length = -along;
            foreach (PathPiece piece in planScratch) length += piece.Length;
            float overrun = BrakeRun(car.Speed, 0f) + 0.1f - (length - stopGap);
            if (overrun > 0f)
            {
                Vector2 end = position;
                Vector2 heading = StreetDirs[HeadingIndex(tangent)];
                if (planScratch.Count > 0)
                {
                    PathPiece last = planScratch[planScratch.Count - 1];
                    EvaluatePiece(last, last.Length, out end, out heading);
                }
                AddStraight(planScratch, ref end, end + heading * overrun, heading);
            }

            List<PathPiece> spent = car.Path;
            car.Path = planScratch;
            planScratch = spent;
            car.Piece = 0;
            car.Along = along;
            car.PlannedGoal = goal;
            car.StopGap = stopGap;
        }

        private void DriveCar(PatrolCar car, float topSpeed, float deltaTime)
        {
            // As fast as the road ahead allows: every bend and the stop at the
            // end have to be reachable under braking.
            float limit = OpenRoad;
            float distance = 0f;
            for (int i = car.Piece; i < car.Path.Count; i++)
            {
                PathPiece piece = car.Path[i];
                limit = Mathf.Min(limit, Mathf.Sqrt(piece.SpeedCap * piece.SpeedCap +
                                                    2f * CarBrake * distance));
                distance += i == car.Piece ? piece.Length - car.Along : piece.Length;
            }
            float room = distance - car.StopGap;
            limit = Mathf.Min(limit, room > 0.02f ? Mathf.Sqrt(2f * CarBrake * room) : 0f);
            // Dropping from a pursuit to a cruise is lifting off, not braking.
            limit = Mathf.Min(limit, Mathf.Max(topSpeed, car.Speed - CarBrake * 0.4f * deltaTime));

            // Never into the back of another car.
            foreach (PatrolCar other in patrolCars)
            {
                if (other == car) continue;
                Vector2 to = other.Position - car.Position;
                float ahead = Vector2.Dot(to, car.Forward);
                float aside = Mathf.Abs(Vector2.Dot(to, RightOf(car.Forward)));
                if (ahead <= 0f || ahead > 20f || aside > 2.6f) continue;
                float gap = ahead - CarSpacing;
                limit = Mathf.Min(limit, gap > 0.02f ? Mathf.Sqrt(2f * CarBrake * gap) : 0f);
            }

            float before = car.Speed;
            car.Speed = Mathf.Max(Mathf.Min(car.Speed + CarAccel * deltaTime, limit),
                                  car.Speed - CarHardBrake * deltaTime);
            car.Braking = car.Speed < before - 0.01f || car.Speed < 0.3f;
            car.ParkedTime = car.Speed < 0.05f ? car.ParkedTime + deltaTime : 0f;

            float step = car.Speed * deltaTime;
            while (step > 0f && car.Piece < car.Path.Count)
            {
                PathPiece piece = car.Path[car.Piece];
                float left = piece.Length - car.Along;
                if (step < left)
                {
                    car.Along += step;
                    EvaluatePiece(piece, car.Along, out car.Position, out car.Forward);
                    break;
                }

                step -= left;
                car.Piece++;
                car.Along = 0f;
                EvaluatePiece(piece, piece.Length, out car.Position, out car.Forward);
            }
            if (car.Piece >= car.Path.Count) car.Speed = 0f;

            car.Root.SetPositionAndRotation(
                new Vector3(car.Position.x, 0f, car.Position.y),
                Quaternion.LookRotation(new Vector3(car.Forward.x, 0f, car.Forward.y), Vector3.up));
        }

        private void UpdateCar(int index, Vector2 player, bool onRoad, float deltaTime)
        {
            PatrolCar car = patrolCars[index];
            Officer officer = car.Officer;
            bool aboard = officer.State == OfficerState.Aboard;

            if (car.Leaving) car.LeaveTime += deltaTime;
            else if (car.Sees || Vector2.Distance(car.Position, knownPosition) < ArrivalRange) car.Arrived = true;

            // A car goes nowhere without its driver.
            if (!aboard)
            {
                DriveCar(car, 0f, deltaTime);
                return;
            }

            car.ReplanTimer -= deltaTime;
            if (car.ReplanTimer <= 0f && (!car.Leaving || !car.LeavePlanned))
            {
                car.ReplanTimer = 0.5f;
                ChooseGoal(index, out Vector2 goal, out float stopGap);
                bool moved = (goal - car.PlannedGoal).sqrMagnitude > 4f * 4f;
                if (moved || car.Path.Count == 0 || stopGap != car.StopGap || car.Leaving)
                    Replan(car, goal, stopGap);
                car.LeavePlanned = car.Leaving;
            }

            float topSpeed = car.Leaving ? LeaveSpeed : car.Sees ? PursuitSpeed : CruiseSpeed;
            DriveCar(car, topSpeed, deltaTime);

            // Parked with the player out of reach: the officer goes on foot.
            bool canGrab = car.Sees && onRoad &&
                           Vector2.Distance(car.Position, player) < CarGrabRange;
            if (hunted && !car.Leaving && car.ParkedTime > 0.7f && !canGrab)
                Dismount(car);
        }

        // ---- Officers ----------------------------------------------------

        private enum OfficerState
        {
            Aboard,
            Chase,
            Search,
            Return
        }

        private sealed class Officer
        {
            public Transform Root;
            public OfficerState State;
            public Vector2 Position;
            public Vector2 Facing = Vector2.up;
            public bool Sees;

            // Chase: the next crumb to run to.
            public int Crumb;
            public float ScanTimer;
            public Vector2 StuckAt;
            public float StuckTimer;
            public int StuckCount;
            public bool Lost;

            // Search: short walks out from where the trail ended, and back.
            public Vector2 Anchor;
            public Vector2 Goal;
            public bool HasGoal;
            public float Pause;

            // Every metre of the way here, for the walk back to the car.
            public readonly List<Vector2> Path = new List<Vector2>(256);

            // Presentation only.
            public Transform Upper;
            public Transform Neck;
            public Transform LegLeft;
            public Transform LegRight;
            public Transform ArmLeft;
            public Transform ArmRight;
            public float Stride;
            public float Pace;
            public float Gait;
            public float HeadYaw;
            public float LookPhase;
        }

        private const float OfficerSearchSpeed = 3.2f;
        private const float OfficerReturnSpeed = 5.5f;
        // A run only counts as clear with more room than the officer's own
        // width, or the officer would snag on the corners it passes.
        private const float OfficerClearance = 0.45f;
        private const float OfficerStridePhase = 2f * Mathf.PI / 2.4f;
        private const float FlashlightRange = 10f;

        private static readonly Vector4 OfficerCoat = new Vector4(0.016f, 0.022f, 0.050f, 0.6f);
        private static readonly Vector4 OfficerTrousers = new Vector4(0.010f, 0.013f, 0.028f, 0.4f);
        private static readonly Color FlashlightWhite = new Color(0.82f, 0.9f, 1f);

        private Officer CreateOfficer()
        {
            // The same build as a citizen, in uniform: dark blue with police
            // blue lines, a peaked cap and a lit badge.
            Transform root = new GameObject("Officer").transform;
            root.SetParent(transform, false);
            Transform upper = CreatePivot("Upper", root, new Vector3(0f, HipHeight, 0f));
            Transform neck = CreatePivot("Neck", upper, new Vector3(0f, 0.65f, 0f));

            Vector3 legSize = new Vector3(0.17f, LegLength, 0.17f);
            Vector3 armSize = new Vector3(0.12f, ArmLength, 0.14f);
            CreateBox("Torso", upper, new Vector3(0f, 0.325f, 0f),
                      new Vector3(0.54f, 0.65f, 0.28f), PoliceBlue, 1f, 0f, OfficerCoat);
            CreateBox("Belt", upper, new Vector3(0f, 0.03f, 0f),
                      new Vector3(0.56f, 0.07f, 0.3f), White, 0.5f, 0f, VisorBody);
            CreateBox("Badge", upper, new Vector3(-0.13f, 0.47f, 0.145f),
                      new Vector3(0.09f, 0.09f, 0.02f), PoliceBlue, 0f, 3f, VisorBody);
            Renderer legLeft = CreateBox("Leg L", root, new Vector3(-0.12f, 0.425f, 0f), legSize,
                                         PoliceBlue, 1f, 0f, OfficerTrousers);
            Renderer legRight = CreateBox("Leg R", root, new Vector3(0.12f, 0.425f, 0f), legSize,
                                          PoliceBlue, 1f, 0f, OfficerTrousers);
            Renderer armLeft = CreateBox("Arm L", upper, new Vector3(-ShoulderOffset, 0.31f, 0f),
                                         armSize, PoliceBlue, 1f, 0f, OfficerCoat);
            Renderer armRight = CreateBox("Arm R", upper, new Vector3(ShoulderOffset, 0.31f, 0f),
                                          armSize, PoliceBlue, 1f, 0f, OfficerCoat);
            CreateBox("Head", neck, new Vector3(0f, 0.13f, 0f),
                      new Vector3(0.26f, 0.26f, 0.26f), PoliceBlue, 1f, 0f, SkinBody);
            CreateBox("Visor", neck, new Vector3(0f, 0.15f, 0.125f),
                      new Vector3(0.2f, 0.055f, 0.03f), PoliceBlue, 0f, 3f, VisorBody);
            CreateBox("Cap", neck, new Vector3(0f, 0.3f, -0.01f),
                      new Vector3(0.3f, 0.09f, 0.3f), PoliceBlue, 1f, 0f, OfficerCoat);
            CreateBox("Peak", neck, new Vector3(0f, 0.265f, 0.19f),
                      new Vector3(0.26f, 0.025f, 0.12f), PoliceBlue, 0.6f, 0f, VisorBody);
            // A torch in the right hand, which is held out in front.
            CreateBox("Torch", upper, new Vector3(ShoulderOffset, 0.15f, 0.47f),
                      new Vector3(0.06f, 0.06f, 0.2f), White, 0.4f, 0f, VisorBody);
            CreateBox("Torch Lens", upper, new Vector3(ShoulderOffset, 0.15f, 0.575f),
                      new Vector3(0.07f, 0.07f, 0.02f), FlashlightWhite, 0f, 6f, VisorBody);

            root.gameObject.SetActive(false);
            return new Officer
            {
                Root = root,
                Upper = upper,
                Neck = neck,
                LegLeft = legLeft.transform,
                LegRight = legRight.transform,
                ArmLeft = armLeft.transform,
                ArmRight = armRight.transform
            };
        }

        private void Dismount(PatrolCar car)
        {
            Officer officer = car.Officer;
            Vector2 left = -RightOf(car.Forward);
            Vector2 door = car.Position + left * 1.6f + car.Forward * 0.2f;
            if (world.IsBlocked(new Vector3(door.x, 0f, door.y)))
                door = car.Position - left * 1.6f + car.Forward * 0.2f;

            ResumeChase(officer);
            officer.Position = door;
            officer.Facing = left;
            officer.Pace = 0f;
            officer.StuckAt = door;
            officer.Lost = false;
            officer.Path.Clear();
            officer.Path.Add(door);
            officer.Root.gameObject.SetActive(true);
            AcquireTrail(officer);
            PlaceOfficer(officer);
        }

        /// <summary>
        /// Picks up the trail from wherever the officer stands: the newest known
        /// crumb there is a clear run to. Failing that, where the player left
        /// the street, and failing that the nearest crumb.
        /// </summary>
        private void AcquireTrail(Officer officer)
        {
            int newest = trailKnown - 1;
            int oldest = OldestCrumb;
            officer.Crumb = trailKnown;
            if (newest < oldest) return;

            for (int i = newest; i >= oldest; i--)
            {
                if (world.IsWalkBlocked(officer.Position, Crumb(i), OfficerClearance)) continue;
                officer.Crumb = i;
                return;
            }
            if (trailStreet >= oldest && trailStreet <= newest)
            {
                officer.Crumb = trailStreet;
                return;
            }

            float nearest = float.PositiveInfinity;
            for (int i = newest; i >= oldest; i--)
            {
                float distance = (Crumb(i) - officer.Position).sqrMagnitude;
                if (distance >= nearest) continue;
                nearest = distance;
                officer.Crumb = i;
            }
        }

        private bool OfficerSees(Officer officer, Vector2 player)
        {
            Vector2 toPlayer = player - officer.Position;
            float distance = toPlayer.magnitude;
            if (distance > OfficerSightRange) return false;
            // Eyes front, with a wide margin; anyone this close is heard anyway.
            if (distance > 5f && Vector2.Dot(officer.Facing, toPlayer) < -0.25f * distance) return false;
            return !world.IsSegmentBlocked(officer.Position, player);
        }

        /// <summary>Where the player climbs out of the dumpster they are in.</summary>
        private Vector2 HideExit()
        {
            NeonDumpster dumpster = world.Dumpsters[hideDumpster];
            float depth = Mathf.Abs(dumpster.Facing.x) * dumpster.HalfSize.x +
                          Mathf.Abs(dumpster.Facing.y) * dumpster.HalfSize.y;
            return dumpster.Center + dumpster.Facing * (depth + 0.75f);
        }

        private void UpdateOfficer(PatrolCar car, Vector2 player, bool warm, float deltaTime)
        {
            Officer officer = car.Officer;
            if (officer.State == OfficerState.Aboard) return;

            Vector2 before = officer.Position;
            switch (officer.State)
            {
                case OfficerState.Chase:
                    ChasePlayer(officer, player, warm, deltaTime);
                    break;
                case OfficerState.Search:
                    SearchAround(officer, warm, deltaTime);
                    break;
                default:
                    ReturnToCar(car, officer, deltaTime);
                    break;
            }
            if (officer.State == OfficerState.Aboard) return;

            float moved = Vector2.Distance(before, officer.Position);
            officer.Pace = deltaTime > 0f ? moved / deltaTime : 0f;
            officer.Stride += moved;
            if (officer.State != OfficerState.Return &&
                (officer.Path.Count == 0 ||
                 (officer.Position - officer.Path[officer.Path.Count - 1]).sqrMagnitude >= 1f))
            {
                officer.Path.Add(officer.Position);
            }
            PlaceOfficer(officer);
            AnimateOfficer(officer, deltaTime);
        }

        private void ChasePlayer(Officer officer, Vector2 player, bool warm, float deltaTime)
        {
            float speed = config.RunSpeed * config.OfficerSpeed;
            // Two officers on one trail do not run through each other.
            foreach (PatrolCar other in patrolCars)
            {
                Officer ahead = other.Officer;
                if (ahead == officer || ahead.State != OfficerState.Chase) continue;
                Vector2 to = ahead.Position - officer.Position;
                if (to.sqrMagnitude < 0.9f * 0.9f && Vector2.Dot(to, officer.Facing) > 0f)
                    speed *= 0.6f;
            }

            // In the open, with the player's whereabouts known: straight at them.
            bool pursuable = !hiding || hideCompromised;
            Vector2 quarry = hiding ? HideExit() : player;
            if (pursuable && (warm || hiding) &&
                !world.IsWalkBlocked(officer.Position, quarry, OfficerClearance))
            {
                officer.Crumb = trailCount;
                if (!hiding || Vector2.Distance(officer.Position, quarry) > 0.3f)
                    StepOfficer(officer, quarry, speed, deltaTime);
                return;
            }

            officer.Crumb = Mathf.Max(officer.Crumb, OldestCrumb);
            if (officer.Crumb >= trailKnown)
            {
                // The end of the trail. Either the player is a step away, or
                // this is where it went cold.
                if (pursuable && (warm || hiding))
                    StepOfficer(officer, quarry, speed, deltaTime);
                else
                    BeginSearch(officer);
                return;
            }

            // Corners the player went round are cut wherever there is a clear
            // run to a crumb further on.
            officer.ScanTimer -= deltaTime;
            if (officer.ScanTimer <= 0f)
            {
                officer.ScanTimer = 0.2f;
                for (int i = trailKnown - 1; i > officer.Crumb; i--)
                {
                    if (world.IsWalkBlocked(officer.Position, Crumb(i), OfficerClearance)) continue;
                    officer.Crumb = i;
                    break;
                }

                // No headway for a while: pick the trail up again from here,
                // and if that does not help either, step away and try from there.
                if ((officer.Position - officer.StuckAt).sqrMagnitude > 0.5f * 0.5f)
                {
                    officer.StuckAt = officer.Position;
                    officer.StuckTimer = 0f;
                    officer.StuckCount = 0;
                }
                else if ((officer.StuckTimer += 0.2f) > 1f)
                {
                    officer.StuckTimer = 0f;
                    if (++officer.StuckCount > 1)
                    {
                        BeginSearch(officer);
                        officer.Lost = true;
                        officer.Pause = 0f;
                        return;
                    }
                    AcquireTrail(officer);
                }
            }

            Vector2 crumb = Crumb(officer.Crumb);
            StepOfficer(officer, crumb, speed, deltaTime);
            if ((crumb - officer.Position).sqrMagnitude < 0.35f * 0.35f) officer.Crumb++;
        }

        private void BeginSearch(Officer officer)
        {
            officer.State = OfficerState.Search;
            officer.Anchor = officer.Position;
            officer.HasGoal = false;
            officer.Pause = 1.2f + (float)random.NextDouble();
        }

        private void SearchAround(Officer officer, bool warm, float deltaTime)
        {
            // Somebody has seen the player again, or they gave themselves away.
            bool lead = hiding ? hideCompromised : warm && officer.Crumb < trailCount;
            if (lead && !officer.Lost)
            {
                ResumeChase(officer);
                return;
            }

            if (officer.Pause > 0f)
            {
                officer.Pause -= deltaTime;
                officer.LookPhase += deltaTime * 1.9f;
                return;
            }

            if (!officer.HasGoal)
            {
                // Out from where the trail ended and back: never further than a
                // clear run from it, so the trail can be picked up again.
                for (int attempt = 0; attempt < 6 && !officer.HasGoal; attempt++)
                {
                    float angle = (float)random.NextDouble() * Mathf.PI * 2f;
                    float reach = 3f + (float)random.NextDouble() * 6f;
                    Vector2 goal = officer.Anchor +
                                   new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * reach;
                    officer.HasGoal =
                        !world.IsBlocked(new Vector3(goal.x, 0f, goal.y)) &&
                        !world.IsWalkBlocked(officer.Position, goal, 0.45f) &&
                        !world.IsWalkBlocked(goal, officer.Anchor, 0.45f);
                    officer.Goal = goal;
                }
                if (!officer.HasGoal)
                {
                    officer.Pause = 1f;
                    return;
                }
            }

            StepOfficer(officer, officer.Goal, officer.Lost ? OfficerReturnSpeed : OfficerSearchSpeed,
                        deltaTime);
            if ((officer.Goal - officer.Position).sqrMagnitude < 0.3f * 0.3f)
            {
                officer.HasGoal = false;
                officer.Pause = 1.2f + (float)random.NextDouble();
                if (officer.Lost)
                {
                    // Clear of whatever was in the way.
                    officer.Lost = false;
                    ResumeChase(officer);
                    AcquireTrail(officer);
                }
            }
        }

        private static void ResumeChase(Officer officer)
        {
            officer.State = OfficerState.Chase;
            officer.StuckAt = officer.Position;
            officer.StuckTimer = 0f;
            officer.StuckCount = 0;
            officer.ScanTimer = 0f;
        }

        private void ReturnToCar(PatrolCar car, Officer officer, float deltaTime)
        {
            // Back the way they came, cutting every corner they can see past.
            officer.ScanTimer -= deltaTime;
            if (officer.ScanTimer <= 0f && officer.Path.Count > 1)
            {
                officer.ScanTimer = 0.3f;
                int first = Mathf.Max(0, officer.Path.Count - 30);
                for (int i = first; i < officer.Path.Count - 1; i++)
                {
                    if (world.IsWalkBlocked(officer.Position, officer.Path[i], OfficerClearance))
                        continue;
                    officer.Path.RemoveRange(i + 1, officer.Path.Count - i - 1);
                    break;
                }
            }

            if (officer.Path.Count > 0)
            {
                Vector2 point = officer.Path[officer.Path.Count - 1];
                StepOfficer(officer, point, OfficerReturnSpeed, deltaTime);
                if ((point - officer.Position).sqrMagnitude < 0.4f * 0.4f)
                    officer.Path.RemoveAt(officer.Path.Count - 1);
                return;
            }

            // The last point of the way back is the door they got out of.
            officer.State = OfficerState.Aboard;
            officer.Root.gameObject.SetActive(false);
            car.ReplanTimer = 0f;
        }

        /// <summary>
        /// One step towards a point. Axis by axis, like the player, so an
        /// officer slides along a wall and is never inside one.
        /// </summary>
        private void StepOfficer(Officer officer, Vector2 target, float speed, float deltaTime)
        {
            Vector2 delta = target - officer.Position;
            float distance = delta.magnitude;
            if (distance < 1e-4f) return;

            Vector2 direction = delta / distance;
            Vector2 next = officer.Position + direction * Mathf.Min(distance, speed * deltaTime);
            if (!world.IsBlocked(new Vector3(next.x, 0f, officer.Position.y)))
                officer.Position.x = next.x;
            if (!world.IsBlocked(new Vector3(officer.Position.x, 0f, next.y)))
                officer.Position.y = next.y;

            float turn = 1f - Mathf.Exp(-deltaTime / 0.08f);
            Vector2 facing = Vector2.Lerp(officer.Facing, direction, turn);
            officer.Facing = facing.sqrMagnitude > 1e-6f ? facing.normalized : direction;
        }

        private static void PlaceOfficer(Officer officer)
        {
            officer.Root.SetPositionAndRotation(
                new Vector3(officer.Position.x, 0f, officer.Position.y),
                Quaternion.LookRotation(new Vector3(officer.Facing.x, 0f, officer.Facing.y),
                                        Vector3.up));
        }

        /// <summary>A run, a search walk or a standing look around, from the pace made good.</summary>
        private static void AnimateOfficer(Officer officer, float deltaTime)
        {
            float blend = 1f - Mathf.Exp(-deltaTime / 0.1f);
            float gait = officer.Pace > 0.3f ? Mathf.Lerp(0.4f, 1f, Mathf.InverseLerp(2f, 7f, officer.Pace)) : 0f;
            officer.Gait = Mathf.Lerp(officer.Gait, gait, blend);

            float phase = officer.Stride * OfficerStridePhase;
            float swing = Mathf.Sin(phase) * 40f * officer.Gait;
            PoseLimb(officer.LegLeft, new Vector3(-0.12f, HipHeight, 0f), swing, 0f, LegLength);
            PoseLimb(officer.LegRight, new Vector3(0.12f, HipHeight, 0f), -swing, 0f, LegLength);
            PoseLimb(officer.ArmLeft, new Vector3(-ShoulderOffset, ShoulderHeight, 0f),
                     -swing * 1.1f - 12f * officer.Gait, 0f, ArmLength);
            // The torch arm stays up.
            PoseLimb(officer.ArmRight, new Vector3(ShoulderOffset, ShoulderHeight, 0f),
                     -40f, 0f, ArmLength);

            officer.Upper.SetLocalPositionAndRotation(
                new Vector3(0f, HipHeight + 0.035f * Mathf.Cos(2f * phase) * officer.Gait, 0f),
                Quaternion.Euler(14f * officer.Gait * officer.Gait, 0f, 0f));

            // Standing still in a search, the head sweeps from side to side.
            bool looking = officer.State == OfficerState.Search && officer.Pause > 0f;
            float headYaw = looking ? Mathf.Sin(officer.LookPhase) * 65f : 0f;
            officer.HeadYaw = Mathf.Lerp(officer.HeadYaw, headYaw, blend);
            officer.Neck.localRotation = Quaternion.Euler(0f, officer.HeadYaw, 0f);
        }

        // ---- The hunt ----------------------------------------------------

        private void UpdatePatrols()
        {
            if (patrolCars.Count == 0)
            {
                pursuerEyes = 0;
                patrolNear = false;
                recognition = 0f;
                return;
            }

            float deltaTime = Time.deltaTime;
            Vector2 player = new Vector2(playerPosition.x, playerPosition.z);
            bool onRoad = !world.IsOffRoad(player);
            bool warm = false;

            if (!hunted && SeenByLeavingPatrol(player, deltaTime))
            {
                // They are there already: nobody has to be told where to come.
                BeginHunt();
                onScene = true;
            }

            if (hunted)
            {
                // Who sees the player right now. Nobody sees into a dumpster.
                int eyes = 0;
                foreach (PatrolCar car in patrolCars)
                {
                    car.Sees = !hiding && !car.Leaving &&
                               Vector2.Distance(car.Position, player) < CarSightRange &&
                               !world.IsSegmentBlocked(car.Position, player);
                    Officer officer = car.Officer;
                    officer.Sees = !hiding &&
                                   (officer.State == OfficerState.Chase ||
                                    officer.State == OfficerState.Search) &&
                                   OfficerSees(officer, player);
                    if (car.Sees) eyes++;
                    if (officer.Sees) eyes++;
                }
                bool seen = eyes > 0;
                pursuerEyes = HideCompromised ? Mathf.Max(1, eyes) : eyes;

                // Until the first car is there, whoever called it in keeps the
                // patrol posted. After that they have only their own eyes.
                sinceSeen = seen || !onScene ? 0f : sinceSeen + deltaTime;
                sinceSighted = seen ? 0f : sinceSighted + deltaTime;
                warm = sinceSeen <= config.TrailMemory;
                spotted = seen || HideCompromised;
                if (warm)
                {
                    LearnTrail();
                    if (!hiding) knownPosition = player;
                }
            }

            for (int i = 0; i < patrolCars.Count; i++)
                UpdateCar(i, player, onRoad, deltaTime);
            foreach (PatrolCar car in patrolCars)
                UpdateOfficer(car, player, warm, deltaTime);
            RemoveDeparted(player);
            if (!hunted) return;

            // The lock fills only while somebody is close enough to grab.
            float grab = 0f;
            bool searching = false;
            foreach (PatrolCar car in patrolCars)
            {
                onScene |= car.Arrived;
                Officer officer = car.Officer;
                searching |= officer.State == OfficerState.Search && !officer.Lost;
                if (officer.State == OfficerState.Aboard)
                {
                    if (car.Sees && onRoad && Vector2.Distance(car.Position, player) < CarGrabRange)
                        grab = Mathf.Max(grab, 1f / CarGrabTime);
                    continue;
                }
                if (officer.State == OfficerState.Return) continue;

                float distance = Vector2.Distance(officer.Position, player);
                if (!hiding && distance < OfficerGrabRange)
                    grab = Mathf.Max(grab, 1f / OfficerGrabTime);
                else if (HideCompromised && distance < HideGrabRange)
                    grab = Mathf.Max(grab, 1f / HideGrabTime);
            }

            lockMeter = grab > 0f
                ? lockMeter + grab * deltaTime
                : Mathf.Max(0f, lockMeter - LockDrain * deltaTime);
            if (lockMeter >= 1f)
            {
                lockMeter = 1f;
                mode = NeonGameMode.Busted;
                bustedTimer = 2.6f;
                LoseBag();
                SaveGame();
                return;
            }

            // With nothing to go on they give up, but not before an officer has
            // reached the end of the trail and had a look round. Sitting in a
            // dumpster nobody saw you get into is as good as a cold trail.
            bool lost = !spotted && onScene && (!warm || hiding);
            lostTime = lost ? lostTime + deltaTime : 0f;
            bool counting = lost && (searching || lostTime > 10f);
            huntState = spotted ? NeonHuntState.Spotted
                : !onScene ? NeonHuntState.Inbound
                : counting ? NeonHuntState.Searching
                : NeonHuntState.Tracking;
            if (!lost) huntExitTimer = HuntExitTime;
            if (!counting) return;

            huntExitTimer -= deltaTime;
            if (huntExitTimer <= 0f) EndHunt();
        }

        /// <summary>
        /// After a hunt. The officers walking back to their cars and the cars,
        /// parked or driving off, see as they did during it. True once one of
        /// them has had the player in sight for long enough to be sure. Nobody
        /// sees into a dumpster, so waiting in one until they are gone is safe,
        /// and climbing out in front of them is not.
        /// </summary>
        private bool SeenByLeavingPatrol(Vector2 player, float deltaTime)
        {
            int eyes = 0;
            foreach (PatrolCar car in patrolCars)
            {
                Officer officer = car.Officer;
                car.Sees = !hiding &&
                           Vector2.Distance(car.Position, player) < CarSightRange &&
                           !world.IsSegmentBlocked(car.Position, player);
                officer.Sees = !hiding && officer.State != OfficerState.Aboard &&
                               OfficerSees(officer, player);
                if (car.Sees) eyes++;
                if (officer.Sees) eyes++;
            }

            pursuerEyes = eyes;
            // A little further once they count as near, so it does not flicker.
            patrolNear = PatrolWithin(player, LeavingRange + (patrolNear ? 8f : 0f));
            recognition = eyes > 0 ? recognition + deltaTime : 0f;
            return recognition >= RecognitionTime;
        }

        /// <summary>Whether a car, or an officer on foot, is closer to a point than this.</summary>
        private bool PatrolWithin(Vector2 point, float range)
        {
            foreach (PatrolCar car in patrolCars)
            {
                if (Vector2.Distance(car.Position, point) < range) return true;
                Officer officer = car.Officer;
                if (officer.State != OfficerState.Aboard &&
                    Vector2.Distance(officer.Position, point) < range) return true;
            }
            return false;
        }

        /// <summary>Takes cars off the street once they have driven out of the player's sight.</summary>
        private void RemoveDeparted(Vector2 player)
        {
            for (int i = patrolCars.Count - 1; i >= 0; i--)
            {
                PatrolCar car = patrolCars[i];
                if (!car.Leaving) continue;

                bool aboard = car.Officer.State == OfficerState.Aboard;
                bool gone = aboard && car.LeavePlanned &&
                            (car.Piece >= car.Path.Count ||
                             (Vector2.Distance(car.Position, player) > 110f &&
                              world.IsSegmentBlocked(car.Position, player)));
                // Whatever went wrong, nobody waits for ever.
                if (!gone && car.LeaveTime < (aboard ? 45f : 90f)) continue;

                Destroy(car.Root.gameObject);
                Destroy(car.Officer.Root.gameObject);
                patrolCars.RemoveAt(i);
                leadCar = -1;
            }
        }

        /// <summary>
        /// Roof strobes, brake lights, torches and the light the cars throw on
        /// the city. Every car flashes on the same clock: red and blue alternate
        /// at 1.9 Hz with a short cross-fade, never faster.
        /// </summary>
        private void UpdatePatrolLights()
        {
            if (patrolCars.Count == 0) return;

            float clock = Mathf.Sin(Time.time * SharedPulseRate);
            float red = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-StrobeFade, StrobeFade, clock));
            float blue = 1f - red;
            Vector3 strobe = new Vector3(
                StrobeRed.r * red + StrobeBlue.r * blue,
                StrobeRed.g * red + StrobeBlue.g * blue,
                StrobeRed.b * red + StrobeBlue.b * blue) * StrobeIntensity;
            Vector3 headlight = new Vector3(HeadlightWhite.r, HeadlightWhite.g, HeadlightWhite.b) *
                                HeadlightIntensity;
            Vector3 torch = new Vector3(FlashlightWhite.r, FlashlightWhite.g, FlashlightWhite.b) * 4f;

            foreach (PatrolCar car in patrolCars)
            {
                // The strobes go out when the hunt is over.
                car.Strobe = Mathf.MoveTowards(car.Strobe, car.Leaving ? 0f : 1f, Time.deltaTime * 2f);

                // A lens that is off keeps a little of its colour, so the bar
                // always reads as one red and one blue lamp.
                Paint(car.RedLight, StrobeRed, 1f,
                      Mathf.Lerp(LensOff, LensLit, red * car.Strobe), CarLens, NoFx);
                Paint(car.BlueLight, StrobeBlue, 1f,
                      Mathf.Lerp(LensOff, LensLit, blue * car.Strobe), CarLens, NoFx);

                int tailLook = car.Braking ? 1 : 0;
                if (tailLook != car.TailLook)
                {
                    car.TailLook = tailLook;
                    foreach (Renderer tailLight in car.TailLights)
                        Paint(tailLight, Red, 0f, car.Braking ? 5f : 2.5f, CarLens, NoFx);
                }

                if (car.Strobe > 0.01f)
                {
                    lights.Submit(car.Root.TransformPoint(StrobeMount), strobe * car.Strobe,
                                  StrobeRange, 0.5f);
                }
            }

            // Dynamic lights are few. Strobes go in first, then the officers'
            // torches, so a headlight is what is dropped when they run out.
            foreach (PatrolCar car in patrolCars)
            {
                Officer officer = car.Officer;
                if (officer.State == OfficerState.Aboard) continue;
                Vector3 pool = new Vector3(officer.Position.x + officer.Facing.x * 3.5f, 0.9f,
                                           officer.Position.y + officer.Facing.y * 3.5f);
                lights.Submit(pool, torch, FlashlightRange, 0.8f);
            }
            foreach (PatrolCar car in patrolCars)
            {
                lights.Submit(car.Root.TransformPoint(HeadlightPool), headlight,
                              HeadlightRange, 1f);
            }
        }

        private void ClearPatrols()
        {
            foreach (PatrolCar car in patrolCars)
            {
                Destroy(car.Root.gameObject);
                Destroy(car.Officer.Root.gameObject);
            }
            patrolCars.Clear();
            leadCar = -1;
            pursuerEyes = 0;
            patrolNear = false;
            recognition = 0f;
        }

        private void EndHunt()
        {
            hunted = false;
            spotted = false;
            suspicion = 55f;
            lockMeter = 0f;
            huntState = NeonHuntState.None;
            pursuerEyes = 0;
            recognition = 0f;
            patrolNear = PatrolWithin(new Vector2(playerPosition.x, playerPosition.z), LeavingRange);
            SaveSoon();

            // Nobody vanishes: officers walk back to their cars, which drive off.
            foreach (PatrolCar car in patrolCars)
            {
                car.Sees = false;
                car.Leaving = true;
                car.LeavePlanned = false;
                car.LeaveTime = 0f;
                car.ReplanTimer = 0f;
                Officer officer = car.Officer;
                officer.Sees = false;
                if (officer.State == OfficerState.Chase || officer.State == OfficerState.Search)
                {
                    officer.State = OfficerState.Return;
                    officer.Lost = false;
                    officer.ScanTimer = 0f;
                }
            }
        }

        // ---- Dumpsters ---------------------------------------------------
        // The world decides where they stand and keeps people from walking
        // through them. Here they get a body, and the player a way in.

        private const float HideReach = 3.5f;
        private const float HideEyeHeight = 1.02f;
        private const float HideEyeBack = 0.15f;
        private const float HideYawLimit = 60f;
        private const float HidePitchDown = 12f;
        private const float HidePitchUp = 8f;
        private const float HideInTime = 0.6f;
        private const float HideOutTime = 0.35f;
        private const float DumpsterDrawDistance = 85f;

        private static readonly Color DumpsterGreen = new Color(0.06f, 0.95f, 0.36f);
        private static readonly Vector4 DumpsterPaint = new Vector4(0.016f, 0.040f, 0.030f, 0.45f);
        private static readonly Vector4 DumpsterDark = new Vector4(0.010f, 0.014f, 0.013f, 0.3f);
        private static readonly Vector4 HideFx = new Vector4(1f, 0f, 0f, 0f);

        private sealed class DumpsterModel
        {
            public Transform Root;
            public Renderer[] Shell;
            public Renderer Plate;
            public bool Shown = true;
        }

        // The shell in the order it is built: body, rim, lid, then a rib and a
        // fork sleeve for each end. Line brightness, and whether the part is
        // the darker steel.
        private static readonly float[] DumpsterLines = { 0.45f, 0.45f, 0.45f, 0.3f, 0.3f, 0.3f, 0.3f };
        private static readonly bool[] DumpsterSteel = { false, false, true, false, true, false, true };

        private DumpsterModel[] dumpsterModels;
        private Transform dumpsterGroup;
        private float dumpsterTimer;
        private int targetDumpster = -1;
        private int litDumpster = -1;

        // Hiding. The blend runs from standing outside (0) to sitting inside (1).
        private bool hiding;
        private bool hideCompromised;
        private int hideDumpster = -1;
        private float hideBlend;
        private Vector3 hideFrom;
        private Vector3 hideReturn;
        private float hideYawFrom;
        private float hidePitchFrom;
        private Transform hideRig;
        private Transform hideLid;

        private void CreateDumpsters()
        {
            dumpsterModels = new DumpsterModel[world.Dumpsters.Count];
            dumpsterGroup = new GameObject("Dumpsters").transform;
            dumpsterGroup.SetParent(transform, false);

            // What the player sees from inside: the walls and the lid as dark
            // slabs around the eye, with a slot between the lid and the front
            // wall to look out through. Drawn like the tool, over everything.
            hideRig = new GameObject("Hideout").transform;
            hideRig.SetParent(transform, false);
            hideRig.gameObject.layer = NeonLayers.PlayerViewOnly;
            hideLid = CreatePivot("Lid", hideRig, new Vector3(0f, 1.15f, -0.62f));
            Renderer[] slabs =
            {
                CreateBox("Front", hideRig, new Vector3(0f, 0.445f, 0.56f),
                          new Vector3(2.3f, 0.89f, 0.12f), DumpsterGreen, 0.35f, 0f, DumpsterDark),
                CreateBox("Back", hideRig, new Vector3(0f, 0.6f, -0.62f),
                          new Vector3(2.3f, 1.3f, 0.1f), DumpsterGreen, 0.2f, 0f, DumpsterDark),
                CreateBox("End L", hideRig, new Vector3(-1.01f, 0.6f, 0f),
                          new Vector3(0.12f, 1.3f, 1.4f), DumpsterGreen, 0.2f, 0f, DumpsterDark),
                CreateBox("End R", hideRig, new Vector3(1.01f, 0.6f, 0f),
                          new Vector3(0.12f, 1.3f, 1.4f), DumpsterGreen, 0.2f, 0f, DumpsterDark),
                CreateBox("Lid", hideLid, new Vector3(0f, 0.05f, 0.7f),
                          new Vector3(2.3f, 0.1f, 1.4f), DumpsterGreen, 0.35f, 0f, DumpsterDark)
            };
            foreach (Renderer slab in slabs)
                Paint(slab, DumpsterGreen, 0.3f, 0f, DumpsterDark, HideFx);
            hideRig.gameObject.SetActive(false);
        }

        private DumpsterModel CreateDumpsterModel(NeonDumpster dumpster)
        {
            // Local +Z points out from the wall; the long side runs along X.
            Transform root = new GameObject("Dumpster").transform;
            root.SetParent(dumpsterGroup, false);
            root.SetPositionAndRotation(
                new Vector3(dumpster.Center.x, 0f, dumpster.Center.y),
                Quaternion.LookRotation(new Vector3(dumpster.Facing.x, 0f, dumpster.Facing.y),
                                        Vector3.up));

            float length = NeonCityWorld.DumpsterLength;
            float depth = NeonCityWorld.DumpsterDepth;
            float front = depth * 0.5f;
            Transform hinge = CreatePivot("Hinge", root, new Vector3(0f, 1.17f, -front));
            hinge.localRotation = Quaternion.Euler(-7f, 0f, 0f);

            var model = new DumpsterModel { Root = root, Shell = new Renderer[DumpsterLines.Length] };
            model.Shell[0] = CreateBox("Body", root, new Vector3(0f, 0.62f, 0f),
                                       new Vector3(length, 1f, depth), DumpsterGreen, 0f, 0f, DumpsterPaint);
            model.Shell[1] = CreateBox("Rim", root, new Vector3(0f, 1.14f, 0f),
                                       new Vector3(length + 0.06f, 0.06f, depth + 0.06f),
                                       DumpsterGreen, 0f, 0f, DumpsterPaint);
            model.Shell[2] = CreateBox("Lid", hinge, new Vector3(0f, 0.03f, front + 0.01f),
                                       new Vector3(length + 0.04f, 0.05f, depth + 0.04f),
                                       DumpsterGreen, 0f, 0f, DumpsterDark);
            for (int end = 0; end < 2; end++)
            {
                float side = end == 0 ? -1f : 1f;
                model.Shell[3 + 2 * end] = CreateBox(
                    "Rib", root, new Vector3(0.5f * side, 0.62f, front + 0.02f),
                    new Vector3(0.07f, 0.9f, 0.04f), DumpsterGreen, 0f, 0f, DumpsterPaint);
                model.Shell[4 + 2 * end] = CreateBox(
                    "Sleeve", root, new Vector3((length * 0.5f + 0.04f) * side, 0.78f, 0f),
                    new Vector3(0.08f, 0.14f, depth * 0.62f), DumpsterGreen, 0f, 0f, DumpsterDark);
                CreateBox("Wheel", root, new Vector3((length * 0.5f - 0.18f) * side, 0.06f, front - 0.14f),
                          new Vector3(0.08f, 0.12f, 0.12f), White, 0f, 0f, CarRubber);
            }
            // A lit plate, so a dumpster can be told from the dark it stands in.
            model.Plate = CreateBox("Plate", root, new Vector3(0f, 0.86f, front + 0.012f),
                                    new Vector3(0.36f, 0.15f, 0.02f), DumpsterGreen, 0f, 1.5f,
                                    DumpsterDark);
            return model;
        }

        /// <summary>The dumpster the ray reaches first within the distance, or -1.</summary>
        private int FindDumpster(Ray ray, float maxDistance, out float hitDistance)
        {
            IReadOnlyList<NeonDumpster> dumpsters = world.Dumpsters;
            float height = NeonCityWorld.DumpsterHeight;
            int found = -1;
            for (int i = 0; i < dumpsters.Count; i++)
            {
                NeonDumpster dumpster = dumpsters[i];
                float dx = dumpster.Center.x - playerPosition.x;
                float dz = dumpster.Center.y - playerPosition.z;
                if (dx * dx + dz * dz > 6f * 6f) continue;

                var bounds = new Bounds(
                    new Vector3(dumpster.Center.x, height * 0.5f, dumpster.Center.y),
                    new Vector3(dumpster.HalfSize.x * 2f, height, dumpster.HalfSize.y * 2f));
                if (!bounds.IntersectRay(ray, out float distance) || distance > maxDistance) continue;
                maxDistance = distance;
                found = i;
            }
            hitDistance = maxDistance;
            return found;
        }

        private void ClimbIn(int index)
        {
            NeonDumpster dumpster = world.Dumpsters[index];
            hiding = true;
            hideDumpster = index;
            hideBlend = 0f;
            // Getting in with eyes on you hides nothing: an officer who had
            // you in sight a moment ago, or a citizen who can point.
            hideCompromised = hunted && (sinceSighted < 1f || activeWatcherCount > 0);

            hideReturn = playerPosition;
            hideFrom = cameraComponent.transform.position;
            Land();
            hideYawFrom = yaw;
            hidePitchFrom = pitch;
            playerPosition = new Vector3(dumpster.Center.x, 0f, dumpster.Center.y);
            hideRig.SetPositionAndRotation(
                playerPosition,
                Quaternion.LookRotation(new Vector3(dumpster.Facing.x, 0f, dumpster.Facing.y),
                                        Vector3.up));
            targetDumpster = -1;
        }

        private void ClimbOut()
        {
            Vector2 exit = HideExit();
            Vector3 spot = new Vector3(exit.x, 0f, exit.y);
            playerPosition = world.IsBlocked(spot) ? hideReturn : spot;
            hiding = false;
            hideCompromised = false;
        }

        /// <summary>Out of the dumpster at once, with nothing left over. For a reset.</summary>
        private void LeaveHideout()
        {
            hiding = false;
            hideCompromised = false;
            hideDumpster = -1;
            hideBlend = 0f;
            targetDumpster = -1;
            if (hideRig != null) hideRig.gameObject.SetActive(false);
        }

        private void ClampHiddenLook()
        {
            NeonDumpster dumpster = world.Dumpsters[hideDumpster];
            float outward = Mathf.Atan2(dumpster.Facing.x, dumpster.Facing.y) * Mathf.Rad2Deg;
            yaw = outward + Mathf.Clamp(Mathf.DeltaAngle(outward, yaw), -HideYawLimit, HideYawLimit);
            pitch = Mathf.Clamp(pitch, -HidePitchUp, HidePitchDown);
        }

        /// <summary>
        /// Carries the eye into the dumpster and back out. While the player is
        /// climbing in the view turns by itself to face the way out.
        /// </summary>
        private void UpdateHiding()
        {
            if (hideDumpster < 0) return;

            hideBlend = Mathf.MoveTowards(hideBlend, hiding ? 1f : 0f,
                                          Time.deltaTime / (hiding ? HideInTime : HideOutTime));
            if (!hiding && hideBlend <= 0f)
            {
                hideDumpster = -1;
                return;
            }

            NeonDumpster dumpster = world.Dumpsters[hideDumpster];
            float ease = Mathf.SmoothStep(0f, 1f, hideBlend);
            if (hiding && hideBlend < 1f)
            {
                float outward = Mathf.Atan2(dumpster.Facing.x, dumpster.Facing.y) * Mathf.Rad2Deg;
                yaw = Mathf.LerpAngle(hideYawFrom, outward, ease);
                pitch = Mathf.Lerp(hidePitchFrom, 0f, ease);
            }

            Vector2 seat = dumpster.Center - dumpster.Facing * HideEyeBack;
            Vector3 inside = new Vector3(seat.x, HideEyeHeight, seat.y);
            Vector3 outside = hiding
                ? hideFrom
                : new Vector3(playerPosition.x, config.EyeHeight, playerPosition.z);
            // Over the front wall first, then down inside: never through it.
            float across = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.7f, hideBlend));
            float down = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 1f, hideBlend));
            Vector3 eye = Vector3.Lerp(outside, inside, across);
            eye.y = Mathf.Lerp(outside.y, inside.y, down);
            cameraComponent.transform.SetPositionAndRotation(eye, Quaternion.Euler(pitch, yaw, 0f));

            // The lid stays up until the player is under it, then comes down.
            float shut = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.7f, 1f, hideBlend));
            float open = 70f * (1f - shut);
            hideLid.localRotation = Quaternion.Euler(-open, 0f, 0f);
        }

        /// <summary>
        /// Builds the dumpsters near the camera, lights up the one under the
        /// crosshair and swaps the one the player is in for its inside.
        /// </summary>
        private void UpdateDumpsters()
        {
            bool inside = hideDumpster >= 0 && hideBlend > 0.55f;
            if (hideRig.gameObject.activeSelf != inside)
                hideRig.gameObject.SetActive(inside);

            int lit = mode == NeonGameMode.Play && !inventoryOpen ? targetDumpster : -1;
            if (lit != litDumpster)
            {
                PaintDumpster(litDumpster, false);
                PaintDumpster(lit, true);
                litDumpster = lit;
            }

            dumpsterTimer -= Time.deltaTime;
            bool sweep = dumpsterTimer <= 0f;
            if (sweep) dumpsterTimer = 0.25f;
            if (!sweep && !inside && hideDumpster < 0) return;

            IReadOnlyList<NeonDumpster> dumpsters = world.Dumpsters;
            Vector3 eye = cameraComponent.transform.position;
            int from = sweep ? 0 : hideDumpster;
            int to = sweep ? dumpsters.Count : hideDumpster + 1;
            for (int i = from; i < to; i++)
            {
                DumpsterModel model = dumpsterModels[i];
                float dx = dumpsters[i].Center.x - eye.x;
                float dz = dumpsters[i].Center.y - eye.z;
                float distance = dx * dx + dz * dz;
                // Built when first seen up close, then only switched on and off.
                float range = DumpsterDrawDistance + (model != null && model.Shown ? 12f : 0f);
                bool shown = distance < range * range && !(inside && i == hideDumpster);
                if (model == null)
                {
                    if (!shown) continue;
                    model = dumpsterModels[i] = CreateDumpsterModel(dumpsters[i]);
                    PaintDumpster(i, i == litDumpster);
                }
                if (shown == model.Shown) continue;
                model.Shown = shown;
                model.Root.gameObject.SetActive(shown);
            }
        }

        private void PaintDumpster(int index, bool lit)
        {
            if (index < 0 || dumpsterModels[index] == null) return;

            DumpsterModel model = dumpsterModels[index];
            for (int i = 0; i < model.Shell.Length; i++)
            {
                Paint(model.Shell[i], DumpsterGreen, lit ? 1f : DumpsterLines[i],
                      lit && i == 0 ? 0.05f : 0f,
                      DumpsterSteel[i] ? DumpsterDark : DumpsterPaint, NoFx);
            }
            Paint(model.Plate, DumpsterGreen, 0f, lit ? 2.2f : 1.2f, DumpsterDark, NoFx);
        }
    }
}
