using System.Numerics;

namespace Resonite.Objects.Avatars.BoneMapping;

internal sealed partial class StructureSolver
{
    private sealed partial class Attempt
    {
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

        private FingerChain PickThumb(int hand, List<FingerChain> chains, Vector3 forward, out string evidence)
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
            FingerChain thumb = PickThumb(hand, chains, _forward, out string thumbEvidence);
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
    }
}
