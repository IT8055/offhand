using System.Globalization;

namespace Offhand.Model;

/// <summary>The numbers a slider or stepper goes through, for an action of the type "value".</summary>
public readonly record struct ValueRange(double Min, double Max, double Step)
{
    public static ValueRange Of(ActionDef a)
    {
        var min = Finite(a.Min, 0);
        var max = Finite(a.Max, 100);
        if (max < min) (min, max) = (max, min);
        if (max == min) max = min + 1;
        var step = Math.Abs(Finite(a.Step, 1));
        return new(min, max, step > 0 ? Math.Min(step, max - min) : 1);

        static double Finite(double? v, double fallback) => v is { } n && double.IsFinite(n) ? Math.Clamp(n, -1e9, 1e9) : fallback;
    }

    /// <summary>The nearest value that is a whole number of steps from the start. The end can always be reached.</summary>
    public double Snap(double value)
    {
        value = Math.Clamp(double.IsFinite(value) ? value : Min, Min, Max);
        if (value >= Max) return Max;
        return Math.Min(Max, Math.Round(Min + Math.Round((value - Min) / Step) * Step, 6));
    }

    public double At(double fraction) => Snap(Min + Math.Clamp(double.IsFinite(fraction) ? fraction : 0, 0, 1) * (Max - Min));
    public double Fraction(double value) => Math.Clamp((value - Min) / (Max - Min), 0, 1);

    /// <summary>Always with a point and without grouping, because it goes into command lines.</summary>
    public static string Text(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
}
