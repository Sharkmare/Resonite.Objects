using Resonite.Assets.Values;

namespace Resonite.Objects.Hands;

public static class HandTransforms
{
    public static Double4x4 AffineInverse(this Double4x4 transform)
    {
        if (!transform.TryAffineInverseFast(out var inverse))
            throw new InvalidOperationException("The transform is singular.");
        // Negating, not subtracting from zero, keeps the sign of a zero translation.
        Double3 back = -inverse.TransformDirection(transform.Translation());
        return inverse with { M03 = back.X, M13 = back.Y, M23 = back.Z };
    }
}
