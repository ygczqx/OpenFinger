namespace OpenFinger.Control.Preview;

/// <summary>
/// 极简 4x4 矩阵（列向量约定，和 glTF / OpenGL 一致）。
/// 用来做蒙皮计算，刻意不依赖 WPF 的 Matrix3D，避免两套约定互相干扰。
/// 存储顺序：m[col * 4 + row]。
/// </summary>
public struct Mat4
{
    public double[] M;   // 16 个元素，列主序

    public static Mat4 Identity()
    {
        var m = new double[16];
        m[0] = m[5] = m[10] = m[15] = 1;
        return new Mat4 { M = m };
    }

    public static Mat4 FromArray(double[] values)
    {
        var copy = new double[16];
        Array.Copy(values, copy, Math.Min(16, values.Length));
        return new Mat4 { M = copy };
    }

    public double this[int row, int col]
    {
        get => M[(col * 4) + row];
        set => M[(col * 4) + row] = value;
    }

    /// <summary>由四元数（x,y,z,w）和位移构造刚体变换：T * R。</summary>
    public static Mat4 FromQuaternionTranslation(double qx, double qy, double qz, double qw, double tx, double ty, double tz)
    {
        var xx = qx * qx;
        var yy = qy * qy;
        var zz = qz * qz;
        var xy = qx * qy;
        var xz = qx * qz;
        var yz = qy * qz;
        var wx = qw * qx;
        var wy = qw * qy;
        var wz = qw * qz;

        var m = Identity().M;
        var mat = new Mat4 { M = m };
        mat[0, 0] = 1 - (2 * (yy + zz));
        mat[0, 1] = 2 * (xy - wz);
        mat[0, 2] = 2 * (xz + wy);
        mat[1, 0] = 2 * (xy + wz);
        mat[1, 1] = 1 - (2 * (xx + zz));
        mat[1, 2] = 2 * (yz - wx);
        mat[2, 0] = 2 * (xz - wy);
        mat[2, 1] = 2 * (yz + wx);
        mat[2, 2] = 1 - (2 * (xx + yy));
        mat[0, 3] = tx;
        mat[1, 3] = ty;
        mat[2, 3] = tz;
        return mat;
    }

    public static Mat4 Multiply(Mat4 a, Mat4 b)
    {
        var result = new double[16];
        for (var col = 0; col < 4; col++)
        {
            for (var row = 0; row < 4; row++)
            {
                double sum = 0;
                for (var k = 0; k < 4; k++)
                {
                    sum += a.M[(k * 4) + row] * b.M[(col * 4) + k];
                }

                result[(col * 4) + row] = sum;
            }
        }

        return new Mat4 { M = result };
    }

    /// <summary>刚体变换的逆：R^T 与 -R^T·t。</summary>
    public Mat4 InverseRigid()
    {
        var result = Identity();
        var mat = result;
        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
            {
                mat[row, col] = this[col, row];
            }
        }

        var tx = this[0, 3];
        var ty = this[1, 3];
        var tz = this[2, 3];
        mat[0, 3] = -((mat[0, 0] * tx) + (mat[0, 1] * ty) + (mat[0, 2] * tz));
        mat[1, 3] = -((mat[1, 0] * tx) + (mat[1, 1] * ty) + (mat[1, 2] * tz));
        mat[2, 3] = -((mat[2, 0] * tx) + (mat[2, 1] * ty) + (mat[2, 2] * tz));
        return mat;
    }

    public readonly (double X, double Y, double Z) TransformPoint(double x, double y, double z)
    {
        var rx = (this[0, 0] * x) + (this[0, 1] * y) + (this[0, 2] * z) + this[0, 3];
        var ry = (this[1, 0] * x) + (this[1, 1] * y) + (this[1, 2] * z) + this[1, 3];
        var rz = (this[2, 0] * x) + (this[2, 1] * y) + (this[2, 2] * z) + this[2, 3];
        return (rx, ry, rz);
    }

    public readonly (double X, double Y, double Z) TransformDirection(double x, double y, double z)
        => ((this[0, 0] * x) + (this[0, 1] * y) + (this[0, 2] * z),
            (this[1, 0] * x) + (this[1, 1] * y) + (this[1, 2] * z),
            (this[2, 0] * x) + (this[2, 1] * y) + (this[2, 2] * z));
}
