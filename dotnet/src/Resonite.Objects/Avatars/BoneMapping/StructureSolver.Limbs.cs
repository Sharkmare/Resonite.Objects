using System.Numerics;

namespace Resonite.Objects.Avatars.BoneMapping;

internal sealed partial class StructureSolver
{
    private sealed partial class Attempt
    {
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
                            best = new LimbFit(cost, path[upper], path[lower], path[end], null, new List<string>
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
                        // a clavicle starts about 0.11 of the arm's length out, well inside a shoulder joint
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
                            best = new LimbFit(cost, path[upper], path[lower], path[end], null, new List<string>
                            {
                                $"structure: mirrored chain above the hips{(hand is not null ? " ending in a hand that branches into fingers" : "")}; upper arm {BipedMapper.Format(upperArm / _bodyHeight)} and forearm {BipedMapper.Format(foreArm / _bodyHeight)} of the body height (ratio {BipedMapper.Format(upperArm / foreArm)})",
                            }, path);
                    }
            return best;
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
                FingerChain thumb = PickThumb(arm.End, chains, Vector3.Zero, out _);
                Vector3 mean = chains.Where(chain => chain != thumb).Aggregate(Vector3.Zero, (sum, chain) => sum + _positions[chain.Nodes[0]])
                    / (chains.Count - 1);
                Vector3 offset = _positions[thumb.Nodes[0]] - mean;
                if (offset.Length() > 0)
                    thumbs += Vector3.Dot(Vector3.Normalize(offset), depth);
            }
            // a knee stands ahead of the hip-to-ankle line, a digitigrade one well ahead, a straight one barely
            double knees = 0;
            foreach (LimbFit leg in new[] { legA, legB })
            {
                Vector3 line = (_positions[leg.Upper] + _positions[leg.End]) / 2;
                knees += Vector3.Dot(_positions[leg.Lower] - line, depth) / Math.Max(_legLength, 1e-6);
            }
            // toes and knees are the surer signs, so thumbs decide only when neither points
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
    }
}
