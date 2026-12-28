using System.Numerics;

namespace Resonite.Objects.Avatars.BoneMapping;

internal sealed partial class StructureSolver
{
    private sealed partial class Attempt
    {
        private double MapSpineAndHead(int hips, int armMeeting)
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

        // A jaw hinges on the middle plane at or below the head joint and reaches forward and down.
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
    }
}
