using Resonite.Assets.Values;

namespace Resonite.Objects.Hands;

/// <summary>Elements.Core's float3 in double precision; every operation here and in Quat follows the engine's formula.</summary>
public readonly record struct Vec3(double X, double Y, double Z)
{
    public static readonly Vec3 Zero = new(0, 0, 0);
    public static readonly Vec3 Right = new(1, 0, 0);
    public static readonly Vec3 Up = new(0, 1, 0);
    public static readonly Vec3 Forward = new(0, 0, 1);

    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator -(Vec3 a) => new(-a.X, -a.Y, -a.Z);
    public static Vec3 operator *(Vec3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vec3 operator *(double s, Vec3 a) => a * s;

    public double SqrMagnitude => X * X + Y * Y + Z * Z;
    public double Magnitude => Math.Sqrt(SqrMagnitude);
    public Vec3 Normalized => Magnitude is var length && length > 0 ? this * (1 / length) : Zero;
    public double this[int axis] => axis switch { 0 => X, 1 => Y, 2 => Z, _ => throw new ArgumentOutOfRangeException(nameof(axis)) };

    public static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    public static Vec3 Cross(Vec3 a, Vec3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    public static Vec3 Min(Vec3 a, Vec3 b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
    public static Vec3 Max(Vec3 a, Vec3 b) => new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));
    public static Vec3 From(Float3 value) => new(value.X, value.Y, value.Z);

    // The record's generated ToString prints every property, and Normalized is a Vec3: it would recurse forever.
    public override string ToString() => FormattableString.Invariant($"({X}, {Y}, {Z})");
}

public readonly record struct Quat(double X, double Y, double Z, double W)
{
    public static readonly Quat Identity = new(0, 0, 0, 1);

    // Inverted, Negated and Normalized are Quats: the generated ToString would recurse through them.
    public override string ToString() => FormattableString.Invariant($"({X}, {Y}, {Z}, {W})");

    public Quat Inverted => new(-X, -Y, -Z, W);
    public Quat Negated => new(-X, -Y, -Z, -W);
    public Quat Normalized
    {
        get
        {
            double length = Math.Sqrt(X * X + Y * Y + Z * Z + W * W);
            return new(X / length, Y / length, Z / length, W / length);
        }
    }

    public static Quat operator *(Quat a, Quat b) => new(
        a.X * b.W + b.X * a.W + a.Y * b.Z - a.Z * b.Y,
        a.Y * b.W + b.Y * a.W + a.Z * b.X - a.X * b.Z,
        a.Z * b.W + b.Z * a.W + a.X * b.Y - a.Y * b.X,
        a.W * b.W - (a.X * b.X + a.Y * b.Y + a.Z * b.Z));

    public static Vec3 operator *(Quat q, Vec3 v)
    {
        double x2 = q.X + q.X, y2 = q.Y + q.Y, z2 = q.Z + q.Z;
        double wx = q.W * x2, wy = q.W * y2, wz = q.W * z2;
        double xx = q.X * x2, xy = q.X * y2, xz = q.X * z2;
        double yy = q.Y * y2, yz = q.Y * z2, zz = q.Z * z2;
        return new(
            (1 - yy - zz) * v.X + (xy - wz) * v.Y + (xz + wy) * v.Z,
            (xy + wz) * v.X + (1 - xx - zz) * v.Y + (yz - wx) * v.Z,
            (xz - wy) * v.X + (yz + wx) * v.Y + (1 - xx - yy) * v.Z);
    }

    public static double Dot(Quat a, Quat b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;

    /// <summary>The angle between two rotations in degrees, whichever hemisphere each is written in.</summary>
    public static double AngleBetween(Quat a, Quat b) => 2 * Math.Acos(Math.Min(1, Math.Abs(Dot(a.Normalized, b.Normalized)))) * 180 / Math.PI;

    public static Quat AxisAngleRadians(Vec3 axis, double radians)
    {
        Vec3 scaled = axis.Normalized * Math.Sin(radians * 0.5);
        return new(scaled.X, scaled.Y, scaled.Z, Math.Cos(radians * 0.5));
    }

    /// <summary>floatQ.LookRotation, including its fallbacks for a forward parallel to up.</summary>
    public static Quat LookRotation(Vec3 forward, Vec3 up)
    {
        if (forward == Vec3.Zero)
            return Identity;
        Vec3 look = forward.Normalized;
        Vec3 side = Vec3.Cross(up, look);
        if (IsApproximatelyZero(side.SqrMagnitude))
        {
            side = Vec3.Cross(AxisAngleRadians(Vec3.Right, -Math.PI / 2) * forward, look);
            if (IsApproximatelyZero(side.SqrMagnitude))
                side = Vec3.Cross(AxisAngleRadians(Vec3.Forward, Math.PI / 2) * forward, look);
        }
        side = side * (1 / side.Magnitude);
        Vec3 upward = Vec3.Cross(look, side);
        double trace = side.X + upward.Y + look.Z;
        if (trace > 0)
        {
            double root = Math.Sqrt(trace + 1);
            double factor = 0.5 / root;
            return new((upward.Z - look.Y) * factor, (look.X - side.Z) * factor, (side.Y - upward.X) * factor, root * 0.5);
        }
        if (side.X >= upward.Y && side.X >= look.Z)
        {
            double root = Math.Sqrt(1 + side.X - upward.Y - look.Z);
            double factor = 0.5 / root;
            return new(0.5 * root, (side.Y + upward.X) * factor, (side.Z + look.X) * factor, (upward.Z - look.Y) * factor);
        }
        if (upward.Y > look.Z)
        {
            double root = Math.Sqrt(1 + upward.Y - side.X - look.Z);
            double factor = 0.5 / root;
            return new((upward.X + side.Y) * factor, 0.5 * root, (look.Y + upward.Z) * factor, (look.X - side.Z) * factor);
        }
        {
            double root = Math.Sqrt(1 + look.Z - side.X - upward.Y);
            double factor = 0.5 / root;
            return new((look.X + side.Z) * factor, (look.Y + upward.Z) * factor, 0.5 * root, (side.Y - upward.X) * factor);
        }
    }

    /// <summary>floatQ.FromToRotation for directions.</summary>
    public static Quat FromToRotation(Vec3 from, Vec3 to)
    {
        double dot = Vec3.Dot(from, to);
        if (from == to || from == Vec3.Zero || to == Vec3.Zero)
            return Identity;
        Vec3 cross = Vec3.Cross(from, to);
        if (cross.SqrMagnitude <= 1e-8 && dot < 0)
        {
            Vec3 axis = Vec3.Cross(new Vec3(1, 0, 0), from);
            if (axis.SqrMagnitude <= 1e-8)
                axis = Vec3.Cross(new Vec3(0, 1, 0), from);
            return AxisAngleRadians(axis.Normalized, Math.PI);
        }
        return new Quat(cross.X, cross.Y, cross.Z, Math.Sqrt(from.SqrMagnitude * to.SqrMagnitude) + dot).Normalized;
    }

    /// <summary>MathX.Slerp: clamped, shortest arc, and b itself once the two are equal.</summary>
    public static Quat Slerp(Quat a, Quat b, double lerp)
    {
        if (lerp <= 0)
            return a;
        if (lerp >= 1)
            return b;
        double cosine = Dot(a, b);
        if (cosine < 0)
        {
            b = b.Negated;
            cosine = -cosine;
        }
        if (cosine >= 1)
            return b;
        double angle = Math.Acos(cosine);
        double sine = Math.Sqrt(1 - cosine * cosine);
        double weightA = Math.Sin((1 - lerp) * angle) / sine;
        double weightB = Math.Sin(lerp * angle) / sine;
        return new(a.X * weightA + b.X * weightB, a.Y * weightA + b.Y * weightB, a.Z * weightA + b.Z * weightB, a.W * weightA + b.W * weightB);
    }

    // MathX.Approximately(value, 0f) with its default epsilon of 1e-6.
    private static bool IsApproximatelyZero(double value) => Math.Abs(value) < 1e-6;
}

/// <summary>An affine transform on column vectors, translation in the last column.</summary>
public readonly struct Mat4
{
    private readonly double[] elements;

    private Mat4(double[] elements) => this.elements = elements;

    public double this[int row, int column] => elements[row * 4 + column];

    public static Mat4 Identity { get; } = FromRows(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);

    public static Mat4 FromRows(params double[] rows) =>
        rows.Length == 16 ? new Mat4((double[])rows.Clone()) : throw new ArgumentException("A 4x4 matrix takes 16 values.");

    public static Mat4 From(Float4x4 m) => FromRows(
        m.M00, m.M01, m.M02, m.M03, m.M10, m.M11, m.M12, m.M13,
        m.M20, m.M21, m.M22, m.M23, m.M30, m.M31, m.M32, m.M33);

    public static Mat4 Trs(Vec3 position, Quat rotation, Vec3 scale)
    {
        Vec3 axisX = rotation * Vec3.Right * scale.X, axisY = rotation * Vec3.Up * scale.Y, axisZ = rotation * Vec3.Forward * scale.Z;
        return FromRows(
            axisX.X, axisY.X, axisZ.X, position.X,
            axisX.Y, axisY.Y, axisZ.Y, position.Y,
            axisX.Z, axisY.Z, axisZ.Z, position.Z,
            0, 0, 0, 1);
    }

    public static Mat4 operator *(Mat4 a, Mat4 b)
    {
        var product = new double[16];
        for (int row = 0; row < 4; row++)
        {
            for (int column = 0; column < 4; column++)
            {
                double sum = 0;
                for (int k = 0; k < 4; k++)
                    sum += a[row, k] * b[k, column];
                product[row * 4 + column] = sum;
            }
        }
        return new Mat4(product);
    }

    public Vec3 TransformPoint(Vec3 p) => new(
        this[0, 0] * p.X + this[0, 1] * p.Y + this[0, 2] * p.Z + this[0, 3],
        this[1, 0] * p.X + this[1, 1] * p.Y + this[1, 2] * p.Z + this[1, 3],
        this[2, 0] * p.X + this[2, 1] * p.Y + this[2, 2] * p.Z + this[2, 3]);

    public Vec3 TransformDirection(Vec3 d) => new(
        this[0, 0] * d.X + this[0, 1] * d.Y + this[0, 2] * d.Z,
        this[1, 0] * d.X + this[1, 1] * d.Y + this[1, 2] * d.Z,
        this[2, 0] * d.X + this[2, 1] * d.Y + this[2, 2] * d.Z);

    public Vec3 Translation => new(this[0, 3], this[1, 3], this[2, 3]);

    public Mat4 AffineInverse()
    {
        double a = this[0, 0], b = this[0, 1], c = this[0, 2];
        double d = this[1, 0], e = this[1, 1], f = this[1, 2];
        double g = this[2, 0], h = this[2, 1], i = this[2, 2];
        double determinant = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
        if (Math.Abs(determinant) < 1e-300)
            throw new InvalidOperationException("The transform is singular.");
        double s = 1 / determinant;
        double r00 = (e * i - f * h) * s, r01 = (c * h - b * i) * s, r02 = (b * f - c * e) * s;
        double r10 = (f * g - d * i) * s, r11 = (a * i - c * g) * s, r12 = (c * d - a * f) * s;
        double r20 = (d * h - e * g) * s, r21 = (b * g - a * h) * s, r22 = (a * e - b * d) * s;
        Vec3 t = Translation;
        return FromRows(
            r00, r01, r02, -(r00 * t.X + r01 * t.Y + r02 * t.Z),
            r10, r11, r12, -(r10 * t.X + r11 * t.Y + r12 * t.Z),
            r20, r21, r22, -(r20 * t.X + r21 * t.Y + r22 * t.Z),
            0, 0, 0, 1);
    }
}
