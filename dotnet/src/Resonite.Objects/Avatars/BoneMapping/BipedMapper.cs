using System.Globalization;
using System.Numerics;

namespace Resonite.Objects.Avatars.BoneMapping;

/// <summary>Maps a humanoid skeleton onto the BipedRig bones from its structure, with names as one kind of evidence (ARCHITECTURE.md, "Bone mapping").</summary>
public static class BipedMapper
{
    /// <summary>Receives a line per frame the structure solver tried and why it was dropped or what it cost.</summary>
    public static Action<string>? Trace { get; set; }

    public static BipedMapping Map(Skeleton skeleton, BoneEvidence evidence = BoneEvidence.Both, BodyProportions? proportions = null)
    {
        if (skeleton.Count == 0)
            return new BipedMapping(skeleton.Name, new Dictionary<BipedBone, MappedBone>(), null, new[] { "the skeleton has no nodes" });
        BoneName[] names = skeleton.Nodes.Select(node => BoneName.Read(node.Name)).ToArray();
        if (!evidence.HasFlag(BoneEvidence.Structure))
            return NameMapper.Map(skeleton, names);
        var solver = new StructureSolver(skeleton, names, evidence.HasFlag(BoneEvidence.Names), proportions ?? BodyProportions.Default);
        BipedMapping? mapped = solver.Solve();
        if (mapped is not null)
            return mapped;
        if (evidence.HasFlag(BoneEvidence.Names))
        {
            BipedMapping byName = NameMapper.Map(skeleton, names);
            return new BipedMapping(byName.SkeletonName, byName.Bones, null,
                byName.Notes.Prepend("structure found no body (no mirrored legs and arms); the mapping is from names alone").ToList());
        }
        return new BipedMapping(skeleton.Name, new Dictionary<BipedBone, MappedBone>(), null,
            new[] { "structure found no body (no mirrored legs and arms) and names were not allowed" });
    }

    internal static string Format(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}

internal sealed class StructureSolver
{
    // Costs are squared deviations in units of each measure's spread across humanoid rigs.
    private const double NameReward = 1.5;
    private const double NamePenalty = 1.5;
    private const double HelperPenalty = 1.0;
    private const double CentralTolerance = 0.012;
    private const double MirrorTolerance = 0.025;
    private const double CoincidentFraction = 0.002;

    private readonly Skeleton _skeleton;
    private readonly BoneName[] _names;
    private readonly bool _useNames;
    private readonly Vector3[] _positions;
    private readonly BodyProportions _proportions;

    public StructureSolver(Skeleton skeleton, BoneName[] names, bool useNames, BodyProportions proportions)
    {
        _proportions = proportions;
        _skeleton = skeleton;
        _names = names;
        _useNames = useNames;
        _positions = skeleton.WorldPositions;
    }

    public BipedMapping? Solve()
    {
        Attempt? best = null;
        foreach (Vector3 up in Axes())
            foreach (Vector3 lateral in Axes())
            {
                if (MathF.Abs(Vector3.Dot(up, lateral)) > 0.5f || Vector3.Dot(lateral, Vector3.One) < 0)
                    continue;
                var trial = new Attempt(this, up, lateral);
                Attempt? attempt = trial.Run();
                BipedMapper.Trace?.Invoke($"up {up} lateral {lateral}: {(attempt is null ? "dropped: " + trial.Dropped : "cost " + BipedMapper.Format(attempt.Cost))}");
                if (attempt is not null && (best is null || attempt.Cost < best.Cost))
                    best = attempt;
            }
        return best?.ToMapping();
    }

    private static IEnumerable<Vector3> Axes()
    {
        yield return Vector3.UnitY;
        yield return Vector3.UnitZ;
        yield return Vector3.UnitX;
        yield return -Vector3.UnitY;
        yield return -Vector3.UnitZ;
        yield return -Vector3.UnitX;
    }

    private sealed record LimbFit(double Cost, int Upper, int Lower, int End, int? Next, int? Before, List<string> Evidence, List<int> Path);

    private sealed record FingerChain(List<int> Nodes);

    private sealed class Attempt
    {
        private readonly StructureSolver _solver;
        private readonly Skeleton _skeleton;
        private readonly Vector3[] _positions;
        private readonly Vector3 _up;
        private readonly Vector3 _lateral;
        private readonly double[] _height;
        private readonly double[] _across;
        private double _centre;
        private readonly double _floor;
        private readonly double _bodyHeight;
        private readonly int[] _partner;
        private readonly Dictionary<BipedBone, (int Node, double Cost, List<string> Evidence)> _bones = new();
        private readonly List<string> _notes = new();
        private readonly List<string> _frameEvidence = new();
        private Vector3 _forward;
        private double _legLength;
        private double _forwardDoubt;
        private Vector3 _right;

        public double Cost { get; private set; }

        public string Dropped { get; private set; } = "";

        private BodyProportions Body => _solver._proportions;

        private static double LogCost(double value, Proportion proportion) => Square(Math.Log(value / proportion.Centre) / proportion.Spread);

        private static double LinearCost(double value, Proportion proportion) => Square((value - proportion.Centre) / proportion.Spread);

        private Attempt? Drop(string reason)
        {
            Dropped = reason;
            return null;
        }

        public Attempt(StructureSolver solver, Vector3 up, Vector3 lateral)
        {
            _solver = solver;
            _skeleton = solver._skeleton;
            _positions = solver._positions;
            _up = up;
            _lateral = lateral;
            int count = _skeleton.Count;
            _height = new double[count];
            _across = new double[count];
            for (int node = 0; node < count; node++)
            {
                _height[node] = Vector3.Dot(_positions[node], up);
                _across[node] = Vector3.Dot(_positions[node], lateral);
            }
            // a stray node (a prop parked far below, an orphaned helper) must not set the body's scale
            double[] sorted = _height.OrderBy(value => value).ToArray();
            _floor = sorted[(int)(0.02 * (sorted.Length - 1))];
            _bodyHeight = sorted[(int)Math.Ceiling(0.995 * (sorted.Length - 1))] - _floor;
            _partner = new int[count];
        }

        private double Tolerance(double fraction) => fraction * _bodyHeight;

        private bool IsCentral(int node) => Math.Abs(_across[node] - _centre) <= Tolerance(CentralTolerance);

        private int SideSign(int node) => IsCentral(node) ? 0 : Math.Sign(_across[node] - _centre);

        private double Distance(int a, int b) => Vector3.Distance(_positions[a], _positions[b]);

        public Attempt? Run()
        {
            if (_bodyHeight <= 1e-6 || _skeleton.Count < 10)
                return Drop("too few nodes or no height");
            FindMirrorPairs();
            List<(int A, int B)> pairs = LateralRootPairs();
            if (pairs.Count < 2)
                return Drop($"{pairs.Count} mirrored limb pairs");

            (double Cost, LimbFit A, LimbFit B)? legs = null;
            var legCandidates = new List<(double Cost, LimbFit A, LimbFit B)>();
            foreach ((int a, int b) in pairs)
            {
                LimbFit? fitA = FitLeg(a), fitB = FitLeg(b);
                if (fitA is null || fitB is null)
                    continue;
                double cost = (fitA.Cost + fitB.Cost) / 2 + Asymmetry(fitA, fitB);
                legCandidates.Add((cost, fitA, fitB));
                if (legs is null || cost < legs.Value.Cost)
                    legs = (cost, fitA, fitB);
            }
            if (legs is null)
                return Drop($"no leg pair among {pairs.Count} mirrored pairs");
            (double legCost, LimbFit legA, LimbFit legB) = legs.Value;
            double hipLevel = Math.Max(_height[legA.Upper], _height[legB.Upper]);
            double legLength = _legLength = (Distance(legA.Upper, legA.Lower) + Distance(legA.Lower, legA.End)
                + Distance(legB.Upper, legB.Lower) + Distance(legB.Lower, legB.End)) / 2;

            (double Cost, LimbFit A, LimbFit B)? arms = null;
            foreach ((int a, int b) in pairs)
            {
                if (_height[a] <= hipLevel + Tolerance(0.05) || legA.Path.Contains(a) || legB.Path.Contains(a))
                    continue;
                if (_skeleton.IsAncestor(a, legA.Upper) || _skeleton.IsAncestor(b, legB.Upper))
                    continue;
                LimbFit? fitA = FitArm(a, legLength), fitB = FitArm(b, legLength);
                if (fitA is null || fitB is null)
                    continue;
                double cost = (fitA.Cost + fitB.Cost) / 2 + Asymmetry(fitA, fitB);
                BipedMapper.Trace?.Invoke($"    arm candidate {_skeleton.Nodes[fitA.Upper].Name}/{_skeleton.Nodes[fitA.Lower].Name}/{_skeleton.Nodes[fitA.End].Name} {BipedMapper.Format(cost)}");
                if (arms is null || cost < arms.Value.Cost)
                    arms = (cost, fitA, fitB);
            }
            if (arms is null)
                return Drop($"no arm pair among {pairs.Count} mirrored pairs (legs {_skeleton.Nodes[legA.Upper].Name}, {_skeleton.Nodes[legB.Upper].Name})");
            (double armCost, LimbFit armA, LimbFit armB) = arms.Value;

            // A deform skeleton beside a control one carries a second pair of legs: the pair joining the arms deepest is the body's.
            foreach (var candidate in legCandidates.Where(candidate => candidate.Cost <= legCost + 1.0))
            {
                int joint = _skeleton.LowestCommonAncestor(new[] { candidate.A.Upper, candidate.B.Upper, armA.Upper, armB.Upper });
                int current = _skeleton.LowestCommonAncestor(new[] { legA.Upper, legB.Upper, armA.Upper, armB.Upper });
                if (joint >= 0 && (current < 0 || _skeleton.Depth[joint] > _skeleton.Depth[current]))
                    (legCost, legA, legB) = candidate;
            }
            int hips = _skeleton.LowestCommonAncestor(new[] { legA.Upper, legB.Upper, armA.Upper, armB.Upper });
            if (hips < 0)
                return Drop("the limbs share no ancestor");
            int armMeeting = _skeleton.LowestCommonAncestor(new[] { armA.Upper, armB.Upper });
            DecideForward(legA, legB, armA, armB);
            double spineCost = MapSpineAndHead(hips, armMeeting, legA, legB);
            if (double.IsPositiveInfinity(spineCost))
                return Drop("the arms do not meet above the hips");
            Cost = legCost + armCost + spineCost + UprightPrior() + _forwardDoubt;
            BipedMapper.Trace?.Invoke($"  legs {_skeleton.Nodes[legA.Upper].Name}/{_skeleton.Nodes[legA.Lower].Name}/{_skeleton.Nodes[legA.End].Name} {BipedMapper.Format(legCost)}, arms {_skeleton.Nodes[armA.Upper].Name}/{_skeleton.Nodes[armA.Lower].Name}/{_skeleton.Nodes[armA.End].Name} {BipedMapper.Format(armCost)}, spine and head {BipedMapper.Format(spineCost)}");

            AssignLimbs(legA, legB, BoneKind.UpperLeg, BoneKind.LowerLeg, BoneKind.Foot, BoneKind.Toes, legCost);
            AssignLimbs(armA, armB, BoneKind.UpperArm, BoneKind.LowerArm, BoneKind.Hand, null, armCost);
            AssignShoulders(armA, armB, armMeeting);
            foreach (BipedBone hand in new[] { BipedBone.LeftHand, BipedBone.RightHand })
                if (_bones.TryGetValue(hand, out var mappedHand))
                    MapFingers(mappedHand.Node, hand == BipedBone.LeftHand ? Side.Left : Side.Right);
            MapEyesAndJaw();
            return this;
        }

        // Resonite and Unity stand on Y; a Z-up skeleton is a raw Blender export. Other frames need more evidence.
        private double UprightPrior() => _up == Vector3.UnitY ? 0 : _up == Vector3.UnitZ ? 1.5 : 3;

        private void FindMirrorPairs()
        {
            _centre = Median(_across);
            for (int pass = 0; pass < 2; pass++)
            {
                Array.Fill(_partner, -1);
                var midpoints = new List<double>();
                for (int node = 0; node < _skeleton.Count; node++)
                {
                    if (IsCentral(node))
                        continue;
                    Vector3 mirrored = _positions[node] - (float)(2 * (_across[node] - _centre)) * _lateral;
                    int bestPartner = -1;
                    double bestDistance = Tolerance(MirrorTolerance);
                    for (int other = 0; other < _skeleton.Count; other++)
                    {
                        if (other == node || SideSign(other) != -SideSign(node))
                            continue;
                        double distance = Vector3.Distance(_positions[other], mirrored);
                        // of nodes on one point, prefer the mirror within the same branch: a sibling or the partner's child
                        int parent = _skeleton.Parent(node), otherParent = _skeleton.Parent(other);
                        if (parent != otherParent && (parent < 0 || otherParent < 0 || _partner[parent] != otherParent))
                            distance += Tolerance(MirrorTolerance) * 0.2;
                        if (distance < bestDistance
                            || (distance <= bestDistance + 1e-6 && bestPartner >= 0 && _skeleton.Depth[other] < _skeleton.Depth[bestPartner]))
                        {
                            bestDistance = distance;
                            bestPartner = other;
                        }
                    }
                    _partner[node] = bestPartner;
                    if (bestPartner >= 0)
                        midpoints.Add((_across[node] + _across[bestPartner]) / 2);
                }
                if (midpoints.Count == 0)
                    return;
                _centre = Median(midpoints.ToArray());
            }
        }

        private int LateralRoot(int node)
        {
            int side = SideSign(node);
            while (_skeleton.Parent(node) >= 0 && SideSign(_skeleton.Parent(node)) == side)
                node = _skeleton.Parent(node);
            return node;
        }

        private List<(int A, int B)> LateralRootPairs()
        {
            var pairs = new HashSet<(int, int)>();
            for (int node = 0; node < _skeleton.Count; node++)
            {
                if (_partner[node] < 0 || SideSign(node) <= 0)
                    continue;
                int parent = _skeleton.Parent(node);
                if (parent >= 0 && SideSign(parent) == SideSign(node))
                    continue;
                int other = LateralRoot(_partner[node]);
                pairs.Add((node, other));
            }
            return pairs.ToList();
        }

        private double Asymmetry(LimbFit a, LimbFit b)
        {
            double lengthA = Distance(a.Upper, a.End), lengthB = Distance(b.Upper, b.End);
            double ratio = Math.Log(Math.Max(lengthA, 1e-9) / Math.Max(lengthB, 1e-9));
            return Square(ratio / 0.1);
        }

        private double NameCost(int node, BoneKind kind, List<string>? evidence)
        {
            if (!_solver._useNames)
                return 0;
            BoneName name = _solver._names[node];
            double cost = 0;
            if (name.Kind == kind)
            {
                cost -= name.KindIsWeak ? NameReward / 2 : NameReward;
                evidence?.Add($"name: '{name.Original}' reads as {kind}");
            }
            else if (name.Kind != BoneKind.None && !name.KindIsWeak)
            {
                cost += NamePenalty;
                evidence?.Add($"name: '{name.Original}' reads as {name.Kind}, not {kind}");
            }
            if (name.IsHelper)
            {
                cost += HelperPenalty;
                evidence?.Add($"name: '{name.Original}' reads as a helper bone");
            }
            return cost;
        }

        private LimbFit? FitLeg(int root)
        {
            int lowest = root;
            foreach (int node in _skeleton.Descendants(root))
                if (_height[node] < _height[lowest])
                    lowest = node;
            List<int> path = _skeleton.PathBelow(root, lowest)!;
            path.Insert(0, root);
            if (path.Count < 3)
                return null;
            double reachesFloor = Square(Math.Max(0, (_height[lowest] - _floor) / _bodyHeight - 0.05) / 0.05);
            LimbFit? best = null;
            for (int upper = 0; upper < path.Count - 2; upper++)
                for (int lower = upper + 1; lower < path.Count - 1; lower++)
                    for (int end = lower + 1; end < path.Count; end++)
                    {
                        double thigh = Distance(path[upper], path[lower]), shin = Distance(path[lower], path[end]);
                        if (thigh < Tolerance(0.03) || shin < Tolerance(0.03))
                            continue;
                        double length = thigh + shin;
                        double cost = LogCost(thigh / shin, Body.ThighToShin) + LogCost(length / _bodyHeight, Body.LegToHeight);
                        double footHeight = (_height[path[end]] - _height[lowest]) / length;
                        cost += reachesFloor + Square(Math.Max(0, Math.Log(Body.AnkleHeightLow / Math.Max(footHeight, 0.005))))
                            + Square(Math.Max(0, Math.Log(footHeight / Body.AnkleHeightHigh)) / 0.5);
                        if (end + 1 < path.Count && TurnsForward(path[end], path[end + 1]))
                            cost -= 1;
                        double drop = (_height[path[upper]] - _height[path[end]]) / length;
                        cost += Square(Math.Max(0, 0.75 - drop) / 0.2);
                        Vector3 into = _positions[path[end]] - _positions[path[end - 1]];
                        double steep = into.Length() > Tolerance(CoincidentFraction) ? -Vector3.Dot(Vector3.Normalize(into), _up) : 1;
                        cost += Square(Math.Max(0, 0.6 - steep) / 0.25);
                        cost += Square(Distance(path[0], path[upper]) / Tolerance(0.1));
                        cost += Coincidence(path, upper) + Coincidence(path, lower) + Coincidence(path, end);
                        cost += NameCost(path[upper], BoneKind.UpperLeg, null) + NameCost(path[lower], BoneKind.LowerLeg, null)
                            + NameCost(path[end], BoneKind.Foot, null);
                        if (best is null || cost < best.Cost)
                            best = new LimbFit(cost, path[upper], path[lower], path[end], null, upper > 0 ? path[upper - 1] : null, new List<string>
                            {
                                $"structure: mirrored chain reaching the floor; thigh {BipedMapper.Format(thigh / _bodyHeight)} and shin {BipedMapper.Format(shin / _bodyHeight)} of the body height (ratio {BipedMapper.Format(thigh / shin)}); ankle {BipedMapper.Format(footHeight)} of the leg above the sole",
                            }, path);
                    }
            if (best is null)
                return null;
            int endIndex = best.Path.IndexOf(best.End);
            if (endIndex + 1 < best.Path.Count)
            {
                // the first joint past the ankle, forward or down into a toe root, but not one sitting on the ankle
                int toe = best.Path[endIndex + 1];
                if (Distance(best.End, toe) > Tolerance(0.01) && _height[toe] <= _height[best.End] + Tolerance(0.005))
                    best = best with { Next = toe };
            }
            return best;
        }

        private bool TurnsForward(int from, int to)
        {
            Vector3 step = _positions[to] - _positions[from];
            return step.Length() > Tolerance(0.01) && Math.Abs(Vector3.Dot(Vector3.Normalize(step), _up)) < 0.8;
        }

        // Of nodes sitting on one point, the shallowest is the bone and the rest are helpers.
        private double Coincidence(List<int> path, int index) =>
            index > 0 && Distance(path[index - 1], path[index]) < Tolerance(CoincidentFraction) ? 0.5 : 0;

        private LimbFit? FitArm(int root, double legLength)
        {
            // the hand is the joint the most finger chains leave (a palm bone with two fingers on it is not)
            int? hand = null;
            (int Count, double Reach) handScore = (2, -1);
            foreach (int node in _skeleton.Descendants(root).Prepend(root))
            {
                int count = FingerChains(node, null).Count;
                if (count < 3)
                    continue;
                double reach = Distance(root, node);
                if (count > handScore.Count || (count == handScore.Count && reach > handScore.Reach))
                {
                    handScore = (count, reach);
                    hand = node;
                }
            }
            int far = hand ?? _skeleton.Descendants(root).DefaultIfEmpty(root).MaxBy(node => Distance(root, node));
            List<int> path = _skeleton.PathBelow(root, far)!;
            path.Insert(0, root);
            if (path.Count < 3)
                return null;
            LimbFit? best = null;
            for (int upper = 0; upper < path.Count - 2; upper++)
                for (int lower = upper + 1; lower < path.Count - 1; lower++)
                    for (int end = lower + 1; end < path.Count; end++)
                    {
                        if (hand is not null && end != path.Count - 1)
                            continue;
                        double upperArm = Distance(path[upper], path[lower]), foreArm = Distance(path[lower], path[end]);
                        if (upperArm < Tolerance(0.03) || foreArm < Tolerance(0.03))
                            continue;
                        double length = upperArm + foreArm;
                        // a clavicle starts about 0.11 of the arm's length out, well inside a shoulder joint: ShoulderOut tells them apart
                        double shoulderOut = Math.Abs(_across[path[upper]] - _centre) / length;
                        double cost = LogCost(upperArm / foreArm, Body.UpperArmToForearm) + LogCost(length / legLength, Body.ArmToLeg)
                            + LinearCost(shoulderOut, Body.ShoulderOut);
                        double outward = (Math.Abs(_across[path[end]] - _centre) - Math.Abs(_across[path[upper]] - _centre)) / length;
                        cost += Square(Math.Max(0, 0.3 - outward) / 0.15);
                        cost += Coincidence(path, upper) + Coincidence(path, lower);
                        cost += NameCost(path[upper], BoneKind.UpperArm, null) + NameCost(path[lower], BoneKind.LowerArm, null)
                            + NameCost(path[end], BoneKind.Hand, null);
                        cost -= hand is not null ? 2 : 0;
                        if (best is null || cost < best.Cost)
                            best = new LimbFit(cost, path[upper], path[lower], path[end], null, upper > 0 ? path[upper - 1] : null, new List<string>
                            {
                                $"structure: mirrored chain above the hips{(hand is not null ? " ending in a hand that branches into fingers" : "")}; upper arm {BipedMapper.Format(upperArm / _bodyHeight)} and forearm {BipedMapper.Format(foreArm / _bodyHeight)} of the body height (ratio {BipedMapper.Format(upperArm / foreArm)})",
                            }, path);
                    }
            return best;
        }

        // A child branching into one or two chains is a palm bone, and its chains count as the hand's.
        private List<FingerChain> FingerChains(int hand, Vector3? armDirection) => Deduplicate(FingerChains(hand, hand, armDirection, 0));

        private List<FingerChain> FingerChains(int hand, int from, Vector3? armDirection, int palmDepth)
        {
            var chains = new List<FingerChain>();
            foreach (int child in _skeleton.Children[from])
            {
                List<int>? chain = FollowChain(child);
                if (chain is null)
                {
                    // three or more chains make that child the hand itself, further down the arm
                    if (_skeleton.Children[child].Count >= 2 && palmDepth < 2)
                    {
                        List<FingerChain> palm = FingerChains(hand, child, armDirection, palmDepth + 1);
                        if (palm.Count < 3)
                            chains.AddRange(palm);
                    }
                    continue;
                }
                double reach = Distance(hand, chain[^1]);
                if (chain.Count < 2 || reach < Tolerance(0.015) || reach > Tolerance(0.35))
                    continue;
                if (armDirection is { } direction)
                {
                    Vector3 toEnd = _positions[chain[^1]] - _positions[hand];
                    if (toEnd.Length() > 0 && Vector3.Dot(Vector3.Normalize(toEnd), direction) < -0.2f)
                        continue;
                }
                chains.Add(new FingerChain(chain));
            }
            return chains;
        }

        // A prop or physics copy of a finger can sit on the same joints: the plainer name is kept.
        private List<FingerChain> Deduplicate(List<FingerChain> chains)
        {
            var kept = new List<FingerChain>();
            foreach (FingerChain chain in chains)
            {
                int same = kept.FindIndex(other => Distance(other.Nodes[0], chain.Nodes[0]) < Tolerance(CoincidentFraction));
                if (same < 0)
                    kept.Add(chain);
                else if (_solver._useNames && _solver._names[chain.Nodes[0]].Tokens.Count < _solver._names[kept[same].Nodes[0]].Tokens.Count)
                    kept[same] = chain;
            }
            return kept;
        }

        private List<int>? FollowChain(int start)
        {
            var chain = new List<int> { start };
            int current = start;
            while (true)
            {
                List<int> children = _skeleton.Children[current];
                if (children.Count == 0)
                    return chain;
                List<int> branching = children.Where(child => _skeleton.Children[child].Count > 0).ToList();
                int next;
                if (children.Count == 1)
                    next = children[0];
                else if (branching.Count == 1)
                    next = branching[0];
                else if (branching.Count == 0)
                    next = children.MaxBy(child => Distance(current, child));
                else
                    return chain.Count == 1 ? null : chain;
                chain.Add(next);
                current = next;
                if (chain.Count > 8)
                    return null;
            }
        }

        private double MapSpineAndHead(int hips, int armMeeting, LimbFit legA, LimbFit legB)
        {
            if (armMeeting < 0 || (armMeeting != hips && !_skeleton.IsAncestor(hips, armMeeting)))
                return double.PositiveInfinity;
            double cost = 0;
            Record(BipedBone.Hips, hips, 0, $"structure: lowest common ancestor of both legs and both arms");
            NameCheck(BipedBone.Hips, hips, BoneKind.Hips);
            List<int> spine = armMeeting == hips ? new List<int>() : _skeleton.PathBelow(hips, armMeeting)!;
            spine = spine.Where((node, index) => index == 0 || Distance(spine[index - 1], node) >= Tolerance(CoincidentFraction)).ToList();
            if (spine.Count == 0)
            {
                cost += 5;
                _notes.Add("the arms leave the hips directly: no spine bone between them");
            }
            else
                AssignSpine(spine);

            List<int> upward = UpwardChain(armMeeting);
            if (upward.Count == 0)
                return cost + 5;
            double top = upward.Max(node => _height[node]);
            foreach (int node in upward)
                foreach (int below in _skeleton.Descendants(node))
                    top = Math.Max(top, _height[below]);
            double span = Math.Max(top - _height[armMeeting], Tolerance(0.01));
            int head = -1;
            double bestScore = double.NegativeInfinity;
            foreach (int node in upward)
            {
                // ear and hair roots branch like a head joint, but their pair is not ahead
                double fraction = (_height[node] - _height[armMeeting]) / span;
                double score = -LinearCost(fraction, Body.HeadFraction);
                score += 0.4 * Math.Min(_skeleton.Children[node].Count, 5);
                if (HasFacePair(node))
                    score += 2.5;
                if (_skeleton.Children[node].Count == 0)
                    score -= 3;
                score -= NameCost(node, BoneKind.Head, null) * 4;
                if (score > bestScore)
                {
                    bestScore = score;
                    head = node;
                }
            }
            // on a furred or horned head the structural favourite is often a root just above the named head
            if (_solver._useNames && upward.FirstOrDefault(node => IsPlainly(node, BoneKind.Head), -1) is >= 0 and int named)
                head = named;
            Record(BipedBone.Head, head, Math.Max(0, -bestScore), "structure: joint on the central chain above the arms where the face and head branch");
            NameCheck(BipedBone.Head, head, BoneKind.Head);
            int headIndex = upward.IndexOf(head);
            if (headIndex > 0)
            {
                Record(BipedBone.Neck, upward[0], Math.Max(0, -bestScore), "structure: first joint of the central chain between the arms and the head");
                NameCheck(BipedBone.Neck, upward[0], BoneKind.Neck);
            }
            return cost + Math.Max(0, -bestScore);
        }

        private bool HasFacePair(int node)
        {
            foreach (int child in _skeleton.Children[node])
            {
                int partner = _partner[child];
                if (partner < 0 || _skeleton.Parent(partner) != node)
                    continue;
                double ahead = Vector3.Dot(_positions[child] - _positions[node], _forward) / Math.Max(_legLength, 1e-6);
                if (ahead > 0.01)
                    return true;
            }
            return false;
        }

        private List<int> UpwardChain(int start)
        {
            var chain = new List<int>();
            int current = start;
            while (true)
            {
                int next = -1;
                double reach = double.NegativeInfinity;
                foreach (int child in _skeleton.Children[current])
                {
                    if (Math.Abs(_across[child] - _centre) > Tolerance(CentralTolerance * 3))
                        continue;
                    double childReach = _skeleton.Descendants(child).Select(node => _height[node]).DefaultIfEmpty(_height[child]).Max();
                    childReach = Math.Max(childReach, _height[child]);
                    if (childReach > reach && childReach > _height[current] - Tolerance(0.01))
                    {
                        reach = childReach;
                        next = child;
                    }
                }
                if (next < 0)
                    return chain;
                chain.Add(next);
                current = next;
            }
        }

        private void AssignSpine(List<int> spine)
        {
            var slots = new[] { BipedBone.Spine, BipedBone.Chest, BipedBone.UpperChest };
            var kinds = new[] { BoneKind.Spine, BoneKind.Chest, BoneKind.UpperChest };
            var chosen = new int[3] { -1, -1, -1 };
            // "Chest" is often the third of three bones, so names place the chest only on a longer chain
            if (_solver._useNames && spine.Count >= 4)
                for (int slot = 1; slot < 3; slot++)
                {
                    int named = spine.FindIndex(node => _solver._names[node].Kind == kinds[slot]);
                    if (named > 0)
                        chosen[slot] = named;
                }
            chosen[0] = 0;
            if (spine.Count >= 2 && chosen[1] < 0 && chosen[2] < 0)
            {
                if (spine.Count == 2)
                    chosen[1] = 1;
                else
                {
                    chosen[1] = 1;
                    chosen[2] = spine.Count - 1;
                }
            }
            else if (spine.Count >= 2 && chosen[1] < 0)
                chosen[1] = chosen[2] > 1 ? 1 : -1;
            else if (spine.Count >= 3 && chosen[2] < 0 && chosen[1] < spine.Count - 1)
                chosen[2] = spine.Count - 1;
            for (int slot = 0; slot < 3; slot++)
            {
                if (chosen[slot] < 0)
                    continue;
                int node = spine[chosen[slot]];
                Record(slots[slot], node, 0, $"structure: bone {chosen[slot] + 1} of {spine.Count} on the chain from the hips to where the arms meet");
                NameCheck(slots[slot], node, kinds[slot]);
            }
        }

        private void DecideForward(LimbFit legA, LimbFit legB, LimbFit armA, LimbFit armB)
        {
            Vector3 depth = Vector3.Normalize(Vector3.Cross(_up, _lateral));
            double toes = 0;
            foreach (LimbFit leg in new[] { legA, legB })
            {
                int tip = leg.Next ?? _skeleton.Descendants(leg.End).DefaultIfEmpty(leg.End).MaxBy(node => Distance(leg.End, node));
                Vector3 step = _positions[tip] - _positions[leg.End];
                if (step.Length() > Tolerance(0.01))
                    toes += Vector3.Dot(Vector3.Normalize(step), depth);
            }
            double thumbs = 0;
            foreach (LimbFit arm in new[] { armA, armB })
            {
                List<FingerChain> chains = FingerChains(arm.End, null);
                if (chains.Count < 3)
                    continue;
                FingerChain thumb = PickThumb(arm.End, chains, null, Vector3.Zero, out _);
                Vector3 mean = chains.Where(chain => chain != thumb).Aggregate(Vector3.Zero, (sum, chain) => sum + _positions[chain.Nodes[0]])
                    / (chains.Count - 1);
                Vector3 offset = _positions[thumb.Nodes[0]] - mean;
                if (offset.Length() > 0)
                    thumbs += Vector3.Dot(Vector3.Normalize(offset), depth);
            }
            // a knee stands ahead of the line from hip to ankle (a digitigrade one well ahead, a straight one barely)
            double knees = 0;
            foreach (LimbFit leg in new[] { legA, legB })
            {
                Vector3 line = (_positions[leg.Upper] + _positions[leg.End]) / 2;
                knees += Vector3.Dot(_positions[leg.Lower] - line, depth) / Math.Max(_legLength, 1e-6);
            }
            // toes and knees are the surer signs; thumbs decide only when neither points
            double total = toes + Math.Clamp(4 * knees, -1.5, 1.5);
            if (Math.Abs(total) < 0.3)
                total += 0.5 * thumbs;
            _forward = total >= 0 ? depth : -depth;
            _right = Vector3.Normalize(Vector3.Cross(_up, _forward));
            _frameEvidence.Add($"structure: forward from the toes ({BipedMapper.Format(toes)}), the knees ({BipedMapper.Format(knees)}) and the thumbs ({BipedMapper.Format(thumbs)})");
            if (Math.Abs(total) < 0.2)
            {
                _forwardDoubt = 1;
                _notes.Add("forward is uncertain: neither toes nor thumbs point clearly");
            }
        }

        private bool _sidesFlipped;

        private Side LimbSide(int node)
        {
            Side side = Vector3.Dot(_lateral, _right) > 0 == _across[node] > _centre ? Side.Right : Side.Left;
            return _sidesFlipped ? BipedBones.Opposite(side) : side;
        }

        private void AssignLimbs(LimbFit a, LimbFit b, BoneKind upper, BoneKind lower, BoneKind end, BoneKind? next, double cost)
        {
            if (_solver._useNames && upper == BoneKind.UpperLeg)
            {
                int agree = 0, disagree = 0;
                foreach (LimbFit limb in new[] { a, b })
                    foreach (int node in limb.Path)
                        if (_solver._names[node].Side is { } named)
                        {
                            if (named == LimbSide(node)) agree++;
                            else disagree++;
                        }
                if (disagree >= 2 && disagree > 2 * agree)
                {
                    _sidesFlipped = true;
                    _frameEvidence.Add($"name: {disagree} leg bone names give the opposite side to the geometry ({agree} agree); the names decide left and right");
                }
            }
            foreach (LimbFit limb in new[] { a, b })
            {
                Side side = LimbSide(limb.Upper);
                Record(BipedBones.Limb(upper, side), limb.Upper, cost, limb.Evidence[0] + ", first joint");
                Record(BipedBones.Limb(lower, side), limb.Lower, cost, limb.Evidence[0] + ", middle joint");
                Record(BipedBones.Limb(end, side), limb.End, cost, limb.Evidence[0] + ", last joint");
                NameCheck(BipedBones.Limb(upper, side), limb.Upper, upper);
                NameCheck(BipedBones.Limb(lower, side), limb.Lower, lower);
                NameCheck(BipedBones.Limb(end, side), limb.End, end);
                if (next is { } nextKind && limb.Next is { } toe)
                {
                    Record(BipedBones.Limb(nextKind, side), toe, cost, "structure: first joint past the ankle, leaving it forward");
                    NameCheck(BipedBones.Limb(nextKind, side), toe, nextKind);
                }
            }
        }

        private void AssignShoulders(LimbFit a, LimbFit b, int armMeeting)
        {
            foreach (LimbFit limb in new[] { a, b })
            {
                int parent = _skeleton.Parent(limb.Upper);
                if (parent < 0 || parent == armMeeting || _skeleton.IsAncestor(parent, armMeeting))
                    continue;
                Side side = LimbSide(limb.Upper);
                Record(BipedBones.Limb(BoneKind.Shoulder, side), parent, 0, "structure: the joint between the spine and the upper arm");
                NameCheck(BipedBones.Limb(BoneKind.Shoulder, side), parent, BoneKind.Shoulder);
            }
        }

        private FingerChain PickThumb(int hand, List<FingerChain> chains, Side? side, Vector3 forward, out string evidence)
        {
            if (_solver._useNames)
            {
                FingerChain? named = chains.FirstOrDefault(chain => chain.Nodes.Any(node => _solver._names[node].Kind == BoneKind.Thumb));
                if (named is not null)
                {
                    evidence = $"name: '{_solver._names[named.Nodes.First(node => _solver._names[node].Kind == BoneKind.Thumb)].Original}' reads as the thumb";
                    return named;
                }
            }
            Vector3 meanDirection = Vector3.Zero;
            foreach (FingerChain chain in chains)
                meanDirection += Direction(hand, chain);
            FingerChain? best = null;
            double bestScore = double.NegativeInfinity;
            double meanLength = chains.Average(chain => ChainLength(hand, chain));
            foreach (FingerChain chain in chains)
            {
                Vector3 others = Vector3.Normalize(meanDirection - Direction(hand, chain));
                double deviation = Math.Acos(Math.Clamp(Vector3.Dot(Direction(hand, chain), others), -1, 1));
                double ahead = Vector3.Dot(_positions[chain.Nodes[0]] - _positions[hand], forward) / meanLength;
                double shorter = 1 - ChainLength(hand, chain) / meanLength;
                double score = 2 * deviation + 1.5 * ahead + shorter;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = chain;
                }
            }
            evidence = "structure: the chain leaving the hand at the widest angle to the others, ahead of them";
            return best!;
        }

        private Vector3 Direction(int hand, FingerChain chain)
        {
            Vector3 toEnd = _positions[chain.Nodes[^1]] - _positions[hand];
            return toEnd.Length() > 0 ? Vector3.Normalize(toEnd) : Vector3.Zero;
        }

        private double ChainLength(int hand, FingerChain chain)
        {
            double length = Distance(hand, chain.Nodes[0]);
            for (int index = 1; index < chain.Nodes.Count; index++)
                length += Distance(chain.Nodes[index - 1], chain.Nodes[index]);
            return length;
        }

        private void MapFingers(int hand, Side side)
        {
            int lower = _skeleton.Parent(hand);
            Vector3? armDirection = lower >= 0 && Distance(lower, hand) > 0 ? Vector3.Normalize(_positions[hand] - _positions[lower]) : null;
            List<FingerChain> chains = FingerChains(hand, armDirection);
            if (chains.Count < 2)
            {
                _notes.Add($"the {side.ToString().ToLowerInvariant()} hand has {chains.Count} finger chain(s): no fingers mapped");
                return;
            }
            FingerChain thumb = PickThumb(hand, chains, side, _forward, out string thumbEvidence);
            BipedMapper.Trace?.Invoke($"  {side} hand {_skeleton.Nodes[hand].Name}: chains {string.Join(", ", chains.Select(chain => string.Join("/", chain.Nodes.Select(node => _skeleton.Nodes[node].Name))))}");
            var rest = chains.Where(chain => chain != thumb)
                .OrderBy(chain => Vector3.Distance(_positions[chain.Nodes[0]], _positions[thumb.Nodes[0]])).ToList();
            var assignment = new List<(FingerChain Chain, Finger Finger, string Evidence)> { (thumb, Finger.Thumb, thumbEvidence) };
            Finger[] order = { Finger.Index, Finger.Middle, Finger.Ring, Finger.Pinky };
            var namedFingers = new Dictionary<FingerChain, Finger>();
            if (_solver._useNames)
                foreach (FingerChain chain in rest)
                {
                    BoneKind? named = chain.Nodes.Select(node => _solver._names[node].Kind).FirstOrDefault(BipedBones.IsFinger);
                    if (named is { } kind && kind != BoneKind.None && kind != BoneKind.Thumb)
                        namedFingers[chain] = BipedBones.FingerOf(kind);
                }
            var taken = new HashSet<Finger>(namedFingers.Values);
            int position = 0;
            foreach (FingerChain chain in rest)
            {
                if (namedFingers.TryGetValue(chain, out Finger named))
                {
                    assignment.Add((chain, named, $"name: '{_solver._names[chain.Nodes[0]].Original}' reads as the {named} finger"));
                    continue;
                }
                while (position < order.Length && taken.Contains(order[position]))
                    position++;
                // a weapon or prop socket is an extra chain: skip it, named fingers after it still count
                if (position >= order.Length)
                    continue;
                assignment.Add((chain, order[position], $"structure: finger {position + 1} of {rest.Count} counted from the thumb"));
                taken.Add(order[position]);
            }
            foreach ((FingerChain chain, Finger finger, string evidence) in assignment)
                MapFingerSegments(hand, chain, finger, side, evidence);
        }

        private void MapFingerSegments(int hand, FingerChain chain, Finger finger, Side side, string evidence)
        {
            List<int> nodes = chain.Nodes;
            FingerSegment[] segments;
            if (finger == Finger.Thumb)
                segments = new[] { FingerSegment.Metacarpal, FingerSegment.Proximal, FingerSegment.Distal, FingerSegment.Tip };
            else
            {
                bool metacarpal = nodes.Count >= 2 && Distance(hand, nodes[0]) < 0.8 * Distance(nodes[0], nodes[1]);
                if (_solver._useNames && _solver._names[nodes[0]].Segment == FingerSegment.Metacarpal)
                    metacarpal = true;
                segments = metacarpal
                    ? new[] { FingerSegment.Metacarpal, FingerSegment.Proximal, FingerSegment.Intermediate, FingerSegment.Distal, FingerSegment.Tip }
                    : new[] { FingerSegment.Proximal, FingerSegment.Intermediate, FingerSegment.Distal, FingerSegment.Tip };
            }
            for (int index = 0; index < nodes.Count && index < segments.Length; index++)
            {
                BipedBone bone = BipedBones.FingerBone(finger, segments[index], side);
                Record(bone, nodes[index], 0, $"{evidence}; joint {index + 1} of the chain");
                NameCheck(bone, nodes[index], BipedBones.KindOf(finger));
            }
        }

        private void MapEyesAndJaw()
        {
            if (!_bones.TryGetValue(BipedBone.Head, out var head))
                return;
            int headNode = head.Node;
            (int Left, int Right, double Score, double Rank)? eyes = null;
            foreach (int node in _skeleton.Descendants(headNode))
            {
                int partner = _partner[node];
                if (partner < 0 || LimbSide(node) != Side.Left || !_skeleton.IsAncestor(headNode, partner))
                    continue;
                if (_skeleton.Depth[node] - _skeleton.Depth[headNode] > 3)
                    continue;
                // in leg lengths: an eye sits ahead of the head joint and not below it
                double ahead = Vector3.Dot(_positions[node] - _positions[headNode], _forward) / _legLength;
                double apart = Math.Abs(_across[node] - _centre) / _legLength;
                double above = (_height[node] - _height[headNode]) / _legLength;
                double score = -LinearCost(apart, Body.EyeApart) - Square(Math.Max(0, 0.01 - ahead) / 0.015) - Square(Math.Max(0, -above) / 0.03);
                score -= 0.5 * (_skeleton.Depth[node] - _skeleton.Depth[headNode] - 1);
                score -= _skeleton.Children[node].Count > 1 ? 1 : 0;
                score -= NameCost(node, BoneKind.Eye, null) * 4;
                if (_solver._useNames && _solver._names[node].Kind is not BoneKind.None and not BoneKind.Eye)
                    score -= 3;
                // a pair plainly named as eyes ranks above every unnamed pair
                double rank = score + (_solver._useNames && IsPlainly(node, BoneKind.Eye) && IsPlainly(partner, BoneKind.Eye) ? 100 : 0);
                if (eyes is null || rank > eyes.Value.Rank)
                    eyes = (node, partner, score, rank);
            }
            if (eyes is { } found && found.Rank > -2)
            {
                (int left, int right) = (found.Left, found.Right);
                // the facing of a head is the least certain part of the frame, so names agreeing on the other side win
                if (_solver._useNames && _solver._names[left].Side == Side.Right && _solver._names[right].Side == Side.Left)
                    (left, right) = (right, left);
                Record(BipedBone.LeftEye, left, Math.Max(0, -found.Score), "structure: mirrored pair just ahead of and above the head joint");
                Record(BipedBone.RightEye, right, Math.Max(0, -found.Score), "structure: mirrored pair just ahead of and above the head joint");
                NameCheck(BipedBone.LeftEye, left, BoneKind.Eye);
                NameCheck(BipedBone.RightEye, right, BoneKind.Eye);
            }
            else if (_solver._useNames)
            {
                // eyes set so close together that they do not read as a mirrored pair: taken by name under the head
                int NamedEye(Side side) => _skeleton.Descendants(headNode)
                    .Where(node => IsPlainly(node, BoneKind.Eye) && _solver._names[node].Side == side)
                    .DefaultIfEmpty(-1).MinBy(node => node < 0 ? int.MaxValue : _skeleton.Depth[node]);
                int left = NamedEye(Side.Left), right = NamedEye(Side.Right);
                if (left >= 0 && right >= 0)
                {
                    Record(BipedBone.LeftEye, left, 2, "structure: under the head joint");
                    Record(BipedBone.RightEye, right, 2, "structure: under the head joint");
                    NameCheck(BipedBone.LeftEye, left, BoneKind.Eye);
                    NameCheck(BipedBone.RightEye, right, BoneKind.Eye);
                }
            }
            int named = _solver._useNames
                ? _skeleton.Descendants(headNode).Where(node => _solver._names[node].Kind == BoneKind.Jaw)
                    .DefaultIfEmpty(-1).MinBy(node => node < 0 ? int.MaxValue : _skeleton.Depth[node])
                : -1;
            if (named >= 0)
            {
                Record(BipedBone.Jaw, named, 0, "structure: below the head joint");
                NameCheck(BipedBone.Jaw, named, BoneKind.Jaw);
            }
            else if (StructuralJaw(headNode) is { } jaw)
            {
                Record(BipedBone.Jaw, jaw, 1, "structure: unmirrored child of the head on the middle plane, reaching forward and down");
                NameCheck(BipedBone.Jaw, jaw, BoneKind.Jaw);
            }
        }

        // A jaw hinges on the middle plane at or below the head joint and reaches forward and down; hair goes up or back.
        private bool IsPlainly(int node, BoneKind kind) =>
            _solver._names[node] is { Kind: var read, KindIsWeak: false, IsHelper: false } && read == kind;

        private int? StructuralJaw(int headNode)
        {
            int? best = null;
            double bestReach = 0;
            foreach (int child in _skeleton.Children[headNode])
            {
                if (_partner[child] >= 0 || _skeleton.Children[child].Count == 0)
                    continue;
                if (_solver._useNames && _solver._names[child].Kind != BoneKind.None)
                    continue;
                if (Math.Abs(_across[child] - _centre) / _legLength > 0.01 || (_height[child] - _height[headNode]) / _legLength > 0.03)
                    continue;
                int tip = _skeleton.Descendants(child).MaxBy(node => Vector3.Dot(_positions[node] - _positions[child], _forward));
                double reach = Vector3.Dot(_positions[tip] - _positions[child], _forward) / _legLength;
                double drop = (_height[child] - _height[tip]) / _legLength;
                if (reach < 0.05 || drop < 0 || Math.Abs(_across[tip] - _centre) / _legLength > 0.02)
                    continue;
                if (best is null || reach > bestReach)
                {
                    best = child;
                    bestReach = reach;
                }
            }
            return best;
        }

        private void Record(BipedBone bone, int node, double cost, string evidence)
        {
            if (!_bones.ContainsKey(bone))
                _bones[bone] = (node, cost, new List<string> { evidence });
        }

        private void NameCheck(BipedBone bone, int node, BoneKind kind)
        {
            if (_bones.TryGetValue(bone, out var entry) && entry.Node == node)
                NameCost(node, kind, entry.Evidence);
        }

        public BipedMapping ToMapping()
        {
            var bones = new Dictionary<BipedBone, MappedBone>();
            foreach ((BipedBone bone, (int node, double cost, List<string> evidence)) in _bones.OrderBy(entry => entry.Key))
            {
                double structure = Math.Exp(-Math.Max(0, cost) / 4);
                double confidence = 0.2 + 0.5 * structure;
                foreach (string line in evidence)
                {
                    if (line.StartsWith("name:", StringComparison.Ordinal) && line.Contains(" reads as a helper", StringComparison.Ordinal))
                        confidence -= 0.15;
                    else if (line.StartsWith("name:", StringComparison.Ordinal) && line.Contains(", not ", StringComparison.Ordinal))
                        confidence -= 0.3;
                    else if (line.StartsWith("name:", StringComparison.Ordinal))
                        confidence += 0.3;
                }
                bones[bone] = new MappedBone(bone, node, _skeleton.Nodes[node].Name, Math.Clamp(confidence, 0, 1), evidence);
            }
            var frame = new BodyFrame(_up, _forward, _right, (float)_bodyHeight, _frameEvidence);
            return new BipedMapping(_skeleton.Name, bones, frame, _notes);
        }

        private static double Median(double[] values)
        {
            double[] sorted = values.OrderBy(value => value).ToArray();
            return sorted.Length == 0 ? 0 : sorted[sorted.Length / 2];
        }
    }

    private static double Square(double value) => value * value;
}
