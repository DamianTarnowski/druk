namespace Druk.Pages;

/// <summary>Moves points: x becomes A x + C y + E and y becomes B x + D y + F (ISO 32000-1, 8.3.3).</summary>
internal readonly record struct Matrix(double A, double B, double C, double D, double E, double F)
{
    public static Matrix Move(double x, double y) => new(1, 0, 0, 1, x, y);

    /// <summary>From the units of a page to points on the paper as one sees it, from its lower left corner: cropped, turned with the clock and enlarged.</summary>
    public static Matrix Seen(Box crop, int turn, double unit) => turn switch
    {
        90 => new(0, -unit, unit, 0, -crop.Bottom * unit, crop.Right * unit),
        180 => new(-unit, 0, 0, -unit, crop.Right * unit, crop.Top * unit),
        270 => new(0, unit, -unit, 0, crop.Top * unit, -crop.Left * unit),
        _ => new(unit, 0, 0, unit, -crop.Left * unit, -crop.Bottom * unit),
    };

    /// <summary>First this one, then the other.</summary>
    public Matrix Then(Matrix next) => new(
        A * next.A + B * next.C, A * next.B + B * next.D,
        C * next.A + D * next.C, C * next.B + D * next.D,
        E * next.A + F * next.C + next.E, E * next.B + F * next.D + next.F);

    public Matrix Back()
    {
        var size = A * D - B * C;
        return new(D / size, -B / size, -C / size, A / size, (C * F - D * E) / size, (B * E - A * F) / size);
    }

    /// <summary>The least upright rectangle around a rectangle that was moved.</summary>
    public Box Around(Box box)
    {
        Span<double> across = [A * box.Left + C * box.Bottom + E, A * box.Right + C * box.Bottom + E, A * box.Left + C * box.Top + E, A * box.Right + C * box.Top + E];
        Span<double> up = [B * box.Left + D * box.Bottom + F, B * box.Right + D * box.Bottom + F, B * box.Left + D * box.Top + F, B * box.Right + D * box.Top + F];
        across.Sort();
        up.Sort();
        return new(across[0], up[0], across[3], up[3]);
    }
}
