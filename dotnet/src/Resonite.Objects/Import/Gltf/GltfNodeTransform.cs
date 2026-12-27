using System.Text.Json;
using Resonite.Assets.Values;
using static Resonite.Objects.Import.Gltf.RcodeLiterals;

namespace Resonite.Objects.Import.Gltf;

internal static class GltfNodeTransform
{
    // A matrix whose rotation part drifts this far from orthonormal has shear, which a slot cannot hold.
    private const double ShearTolerance = 1e-5;

    // Float rounding of the decomposed parts stays far below this share of the matrix's largest element.
    private const double RecomposeTolerance = 1e-6;

    public static IReadOnlyList<string> Lines(JsonElement node, string label, bool shearAllowed, List<string> refusals, out double droppedShearError)
    {
        droppedShearError = 0;
        bool hasMatrix = node.TryGetProperty("matrix", out JsonElement matrix);
        bool hasParts = node.TryGetProperty("translation", out _) || node.TryGetProperty("rotation", out _) || node.TryGetProperty("scale", out _);
        if (hasMatrix && hasParts)
        {
            refusals.Add($"node {label} has both a matrix and translation, rotation or scale, which glTF forbids");
            return [];
        }
        return hasMatrix ? FromMatrix(Numbers(matrix, "matrix"), label, shearAllowed, refusals, out droppedShearError) : FromParts(node);
    }

    // Mirroring X conjugates by diag(-1, 1, 1): translation x and the quaternion's y and z change sign.
    private static List<string> FromParts(JsonElement node)
    {
        var lines = new List<string>();
        if (node.TryGetProperty("translation", out JsonElement translation))
        {
            float[] parts = Floats(translation, "translation");
            lines.Add($"Position = {Float3(-parts[0], parts[1], parts[2])}");
        }
        if (node.TryGetProperty("rotation", out JsonElement rotation))
        {
            float[] parts = Floats(rotation, "rotation");
            lines.Add($"Rotation = {FloatQ(parts[0], -parts[1], -parts[2], parts[3])}");
        }
        if (node.TryGetProperty("scale", out JsonElement scale))
        {
            float[] parts = Floats(scale, "scale");
            lines.Add($"Scale = {Float3(parts[0], parts[1], parts[2])}");
        }
        return lines;
    }

    private static List<string> FromMatrix(double[] columnMajor, string label, bool shearAllowed, List<string> refusals, out double droppedShearError)
    {
        droppedShearError = 0;
        double At(int row, int column) => columnMajor[column * 4 + row];
        if (At(3, 0) != 0 || At(3, 1) != 0 || At(3, 2) != 0 || At(3, 3) != 1)
        {
            refusals.Add($"node {label}: its matrix's last row is not 0, 0, 0, 1, so it is not an affine transform a slot can hold");
            return [];
        }

        double[,] mirrored = new double[3, 3];
        for (int row = 0; row < 3; row++)
            for (int column = 0; column < 3; column++)
                mirrored[row, column] = (row == 0 ? -1 : 1) * (column == 0 ? -1 : 1) * At(row, column);
        double[] position = [-At(0, 3), At(1, 3), At(2, 3)];

        double[] scale = new double[3];
        for (int column = 0; column < 3; column++)
            scale[column] = Math.Sqrt(mirrored[0, column] * mirrored[0, column] + mirrored[1, column] * mirrored[1, column] + mirrored[2, column] * mirrored[2, column]);
        if (scale.Any(length => length == 0))
        {
            refusals.Add($"node {label}: its matrix flattens an axis to zero, so it has no rotation to decompose");
            return [];
        }
        // A mirror goes on X, the axis the engine's float4x4.Decompose rebuilds from Y and Z.
        if (Determinant(mirrored) < 0)
            scale[0] = -scale[0];

        double[,] rotation = new double[3, 3];
        for (int row = 0; row < 3; row++)
            for (int column = 0; column < 3; column++)
                rotation[row, column] = mirrored[row, column] / scale[column];
        double shear = OrthonormalError(rotation);
        if (shear > ShearTolerance)
        {
            refusals.Add($"node {label}: its matrix shears (its axes are {shear:G3} off perpendicular unit length), and a slot holds position, rotation and scale alone");
            return [];
        }

        float[] quaternion = Quaternion(rotation);
        float[] floatScale = [(float)scale[0], (float)scale[1], (float)scale[2]];
        float[] floatPosition = [(float)position[0], (float)position[1], (float)position[2]];
        double error = RecomposeError(mirrored, quaternion, floatScale);
        double limit = RecomposeTolerance * Math.Max(1, mirrored.Cast<double>().Max(Math.Abs));
        if (error > limit && FitByLength(mirrored, scale) is var (fittedRotation, fittedScale))
        {
            float[] fittedQuaternion = Quaternion(fittedRotation);
            float[] fittedFloatScale = [(float)fittedScale[0], (float)fittedScale[1], (float)fittedScale[2]];
            double fittedError = RecomposeError(mirrored, fittedQuaternion, fittedFloatScale);
            if (fittedError < error)
                (quaternion, floatScale, error) = (fittedQuaternion, fittedFloatScale, fittedError);
        }
        if (error > limit)
        {
            if (!shearAllowed)
            {
                refusals.Add($"node {label}: its matrix rebuilt from a float position, rotation and scale is {error:G3} off, more than float rounding. Accept it with {GltfNodeLosses.MatrixShear} in NodeLosses.");
                return [];
            }
            droppedShearError = error;
        }

        var lines = new List<string>();
        if (floatPosition.Any(value => value != 0))
            lines.Add($"Position = {Float3(floatPosition[0], floatPosition[1], floatPosition[2])}");
        if (quaternion is not [0, 0, 0, 1])
            lines.Add($"Rotation = {FloatQ(quaternion[0], quaternion[1], quaternion[2], quaternion[3])}");
        if (floatScale is not [1, 1, 1])
            lines.Add($"Scale = {Float3(floatScale[0], floatScale[1], floatScale[2])}");
        return lines;
    }

    // A skew costs little on a short axis, so the fit weighs each axis by its length.
    private static (double[,] Rotation, double[] Scale)? FitByLength(double[,] mirrored, double[] scale)
    {
        double longest = scale.Max(Math.Abs);
        Double3[] columns = [.. Enumerable.Range(0, 3).Select(column => new Double3(mirrored[0, column], mirrored[1, column], mirrored[2, column]))];
        Double3[] axes = [.. columns.Select((column, index) => column * (scale[index] / longest / longest))];
        // Higham's iteration for the orthogonal polar factor of the length-weighted axes.
        for (int step = 0; step < 100; step++)
        {
            Double3[] cofactors = [Double3.Cross(axes[1], axes[2]), Double3.Cross(axes[2], axes[0]), Double3.Cross(axes[0], axes[1])];
            double determinant = Double3.Dot(axes[0], cofactors[0]);
            if (!double.IsNormal(determinant))
                return null;
            double balance = Math.Pow(Math.Abs(determinant), -1.0 / 3);
            Double3[] next = [.. axes.Select((axis, index) => axis * (balance / 2) + cofactors[index] * (1 / (2 * balance * determinant)))];
            double change = Enumerable.Range(0, 3).Max(index => (next[index] - axes[index]).Magnitude());
            axes = next;
            if (change < 1e-15)
                break;
        }
        var rotation = new double[3, 3];
        for (int column = 0; column < 3; column++)
            (rotation[0, column], rotation[1, column], rotation[2, column]) = (axes[column].X, axes[column].Y, axes[column].Z);
        return (rotation, [.. columns.Select((column, index) => Double3.Dot(column, axes[index]))]);
    }

    private static double Determinant(double[,] m) =>
        m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0]) + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);

    private static double OrthonormalError(double[,] rotation)
    {
        double worst = 0;
        for (int first = 0; first < 3; first++)
            for (int second = 0; second < 3; second++)
            {
                double dot = rotation[0, first] * rotation[0, second] + rotation[1, first] * rotation[1, second] + rotation[2, first] * rotation[2, second];
                worst = Math.Max(worst, Math.Abs(dot - (first == second ? 1 : 0)));
            }
        return Math.Max(worst, Math.Abs(Determinant(rotation) - 1));
    }

    // Shepperd's method: start from the largest of w, x, y and z, so no division is by a small number.
    private static float[] Quaternion(double[,] r)
    {
        double trace = r[0, 0] + r[1, 1] + r[2, 2];
        double x, y, z, w;
        if (trace > 0)
        {
            double s = Math.Sqrt(trace + 1) * 2;
            (w, x, y, z) = (s / 4, (r[2, 1] - r[1, 2]) / s, (r[0, 2] - r[2, 0]) / s, (r[1, 0] - r[0, 1]) / s);
        }
        else if (r[0, 0] > r[1, 1] && r[0, 0] > r[2, 2])
        {
            double s = Math.Sqrt(1 + r[0, 0] - r[1, 1] - r[2, 2]) * 2;
            (w, x, y, z) = ((r[2, 1] - r[1, 2]) / s, s / 4, (r[0, 1] + r[1, 0]) / s, (r[0, 2] + r[2, 0]) / s);
        }
        else if (r[1, 1] > r[2, 2])
        {
            double s = Math.Sqrt(1 + r[1, 1] - r[0, 0] - r[2, 2]) * 2;
            (w, x, y, z) = ((r[0, 2] - r[2, 0]) / s, (r[0, 1] + r[1, 0]) / s, s / 4, (r[1, 2] + r[2, 1]) / s);
        }
        else
        {
            double s = Math.Sqrt(1 + r[2, 2] - r[0, 0] - r[1, 1]) * 2;
            (w, x, y, z) = ((r[1, 0] - r[0, 1]) / s, (r[0, 2] + r[2, 0]) / s, (r[1, 2] + r[2, 1]) / s, s / 4);
        }
        double length = Math.Sqrt(x * x + y * y + z * z + w * w) * (w < 0 ? -1 : 1);
        return [(float)(x / length), (float)(y / length), (float)(z / length), (float)(w / length)];
    }

    private static double RecomposeError(double[,] expected, float[] q, float[] scale)
    {
        double x = q[0], y = q[1], z = q[2], w = q[3];
        double[,] rotation =
        {
            { 1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w) },
            { 2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w) },
            { 2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y) },
        };
        double worst = 0;
        for (int row = 0; row < 3; row++)
            for (int column = 0; column < 3; column++)
                worst = Math.Max(worst, Math.Abs(rotation[row, column] * scale[column] - expected[row, column]));
        return worst;
    }

    private static float[] Floats(JsonElement list, string member) => [.. list.EnumerateArray().Select(item => item.ReadSingle(member))];

    private static double[] Numbers(JsonElement list, string member) => [.. Floats(list, member)];
}
