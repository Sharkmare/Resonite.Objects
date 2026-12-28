using System.Numerics;

namespace Resonite.Objects.Avatars.BoneMapping;

internal sealed partial class StructureSolver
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

    private sealed record LimbFit(double Cost, int Upper, int Lower, int End, int? Next, List<string> Evidence, List<int> Path);

    private sealed record FingerChain(List<int> Nodes);

    private sealed partial class Attempt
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

            // With a control skeleton beside the deform one, the leg pair joining the arms deepest is the body's.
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
            double spineCost = MapSpineAndHead(hips, armMeeting);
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

        // Resonite and Unity stand on Y and a raw Blender export on Z, so any other up axis costs most.
        private double UprightPrior() => _up == Vector3.UnitY ? 0 : _up == Vector3.UnitZ ? 1.5 : 3;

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

        private bool _sidesFlipped;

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
