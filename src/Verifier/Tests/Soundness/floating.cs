// The types double and float: the operators round, also in the contracts, and a value can be an infinity or NaN.
#nullable enable
using System;
using System.Collections.Generic;

public type Ratio01 = double x where 0 < x && x < 1;
public type Impossible = double x where x < 0 && x > 0;   //! SubsetTypeMayBeEmpty

public closed record Measure
{
    public sealed record Of(double Value) : Measure;
}

// The names of two sorts of the logic.
public closed record Floating
{
    public sealed record Zero(Ref Next) : Floating;
}

public closed record Ref
{
    public sealed record One(int N) : Ref;
}

public class Sensor
{
    public double Last;
    public float[] Samples = new float[4];
}

public static class FloatingPoint
{
    // 0.1 + 0.2 is not 0.3. The compiler computes the constants, and the solver computes nothing.
    public static void Tenth()
    {
        double a = 0.1;
        double b = 0.2;
        assert 0.1 + 0.2 != 0.3;
        assert a + b == b + a;
        assert a + b == 0.3;                              //! AssertionMightNotHold
    }

    public static void Names(Floating.Zero zero, double x, object o)
        requires (zero.Next is Ref.One)
    {
        assert zero.Next is not null;
        assert x == 0;                                    //! AssertionMightNotHold
    }

    public static void Associative(double a, double b, double c)
        requires 0 <= a && a <= 1 && 0 <= b && b <= 1 && 0 <= c && c <= 1
    {
        assert (a + b) + c == a + (b + c);                //! AssertionMightNotHold
    }

    public static void Inverse(double a)
        requires 1 <= a && a <= 100
    {
        assert a / 3 * 3 == a;                            //! AssertionMightNotHold
    }

    // The integers are exact up to 2^53, and 2^24 for float.
    public static void Integers(int n)
    {
        double d = n;
        assert (int)d == n;
        assert d + 1 > d;
        float f = n;
        assert (long)f == n;                              //! AssertionMightNotHold
    }

    public static void BigIntegers(long n)
    {
        double d = n;
        assert d == d;
        assert d + 1 > d;                                 //! AssertionMightNotHold
    }

    public static float SmallInteger(int n)
        requires -1000 <= n && n <= 1000
        ensures result == n
        => n;

    // NaN is different from itself, and every comparison with it is false.
    public static void Reflexive(double x)
    {
        assert x == x;                                    //! AssertionMightNotHold
    }

    public static void Trichotomy(double x, double y)
    {
        assert x < y || x == y || x > y || double.IsNaN(x) || double.IsNaN(y);
        assert x < y || x >= y;                           //! AssertionMightNotHold
    }

    public static void NotANumber()
    {
        double nan = double.NaN;
        assert nan != nan && !(nan < 1) && !(nan >= 1);
        assert double.IsNaN(nan) && !double.IsFinite(nan);
        double r = nan + 1;
        assert !double.IsFinite(r);
        assert r > 0;                                     //! AssertionMightNotHold
    }

    public static bool NullableNaN(double? x)
        ensures result                                    //! PostconditionMightNotHold
        => x == x;

    public static bool NullableNumber(double? x)
        requires x == null || x >= 0
        ensures result
        => x == x;

    public static void Infinity(double x)
        requires double.IsFinite(x)
    {
        double max = double.PositiveInfinity;
        assert x < max && -max < x;
        assert max == max && double.IsInfinity(-max) && double.IsNegativeInfinity(-max);
        assert x + 1 < max;                               //! AssertionMightNotHold
    }

    // The sum of two numbers can be an infinity.
    public static double Overflow(double x)
        requires double.IsFinite(x)
        ensures double.IsFinite(result)                   //! PostconditionMightNotHold
        => x + x;

    public static float SingleOverflow(double x)
        requires 0 <= x && x <= 1E300
        ensures float.IsFinite(result)                    //! PostconditionMightNotHold
        => (float)x;

    public static float SingleFinite(double x)
        requires 0 <= x && x <= 1E30
        ensures 0 <= result && float.IsFinite(result)
        => (float)x;

    // A double loses digits, and a float does not when it becomes a double.
    public static void Conversions(double d, float f)
        requires 0 <= d && d <= 1 && 0 <= f && f <= 1
    {
        double wide = f;
        assert (float)wide == f;
        float narrow = (float)d;
        assert narrow <= 1;
        assert narrow == d;                               //! AssertionMightNotHold
    }

    public static void SingleConstant()
    {
        float f = 0.1f;
        double d = f;
        assert d != 0.1;
        assert d == 0.1;                                  //! AssertionMightNotHold
    }

    public static double Divide(double x, double y) => x / y;      //! DivisionByZero

    // A divisor that is not zero can be NaN, and so can be the quotient.
    public static double DivideNaN(double x, double y)
        requires y != 0 && 0 <= x && x <= 1
        ensures !double.IsNaN(result)                     //! PostconditionMightNotHold
        => x / y;

    public static double DivideInContract(double x, double y)
        ensures result == x / y                           //! DivisionByZero, PostconditionMightNotHold
        => x;

    // Out of the range of the type, the machine gives any value. It does not throw in the unchecked context.
    public static int Truncate(double x)
        requires 0 <= x
        => (int)x;                                        //! OverflowPossible

    public static int TruncateUnchecked(double x) => unchecked((int)x);   //! OverflowPossible

    public static int TruncateNaN(double x)
        requires !(x > 10) && !(x < 0)
        => (int)x;                                        //! OverflowPossible

    public static int TruncateOk(double x)
        requires -10 < x && x < 10
        ensures -9 <= result && result <= 9
        ensures result <= x || x < 0
        ensures result == -10                             //! PostconditionMightNotHold
        => (int)x;

    public static byte ToByte(float x)
        requires -1 < x && x < 256
        => (byte)x;

    public static decimal ToDecimal(double x) => (decimal)x;       //! NotSupportedInVerifiedCode

    public static double FromDecimal(decimal x) => (double)x;      //! NotSupportedInVerifiedCode

    public static double Remainder(double x) => x % 2;    //! NotSupportedInVerifiedCode

    public static string Text(double x) => $"{x}";        //! NotSupportedInVerifiedCode

    // The rounding of the result is a rounding of the type of the operands.
    public static void Precision(float a, float b)
        requires 0 <= a && a <= 1 && 0 <= b && b <= 1
    {
        float s = a + b;
        assert s == a + b;
        assert 0 <= s && s <= 2;
        assert s == (double)a + (double)b;                //! AssertionMightNotHold
    }

    public static void Increments(double x)
        requires 0 <= x && x <= 10
    {
        double y = x;
        y++;
        assert y == x + 1;
        y += 2;
        --y;
        assert 1.9 <= y && y <= 12.1;
        assert y == x;                                    //! AssertionMightNotHold
    }

    // The fields and the elements have the precision of their type.
    public static void Storage(Sensor sensor, double x)
        requires sensor.Samples.Length == 4
        modifies sensor, sensor.Samples
    {
        sensor.Last = x;
        assert sensor.Last == x || double.IsNaN(x);
        sensor.Samples[0] = 0.5f;
        assert sensor.Samples[0] == 0.5;
        float s = sensor.Samples[1];
        assert (float)(double)s == s || float.IsNaN(s);
        assert sensor.Samples[1] == 0.5;                  //! AssertionMightNotHold
    }

    public static void Defaults()
    {
        double[] a = new double[2];
        assert a[0] == 0 && a[1] == 0;
        double d = default;
        assert d == 0.0 && d == -0.0;
        assert a[0] == 1;                                 //! AssertionMightNotHold
    }

    public static int Pattern(double x)
        ensures x == 1.5 ==> result == 1
        ensures double.IsNaN(x) ==> result == 3
        ensures result == 1                               //! PostconditionMightNotHold
        => x switch
        {
            1.5 => 1,
            > 2 => 2,
            double.NaN => 3,
            _ => 0,
        };

    // The components of a record are compared with Equals, for which NaN is equal to itself.
    public static void Records(double x)
    {
        var a = new Measure.Of(x);
        var b = new Measure.Of(x);
        assert a == b;
        assert a.Value == b.Value;                        //! AssertionMightNotHold
    }

    public static Ratio01 Subset(double x)
        requires 0 < x && x <= 1
        => x;                                             //! SubsetConstraintViolation

    public static void NullableConversions(double? d, float? f)
        requires d != null && 0 <= d && d <= 1 && f != null && 0 <= f && f <= 1
    {
        double? wide = f;
        assert (float?)wide == f;
        float? narrow = (float?)d;
        assert narrow <= 1;
        assert narrow == d;                               //! AssertionMightNotHold
    }

    public static void NullableInteger(double? d)
    {
        int? i = (int?)d;                                 //! OverflowPossible
    }

    public static void Tuples(double x)
        requires 0 <= x && x <= 1
    {
        (double, int) wide = (x, 1);
        (float, int) narrow = ((float, int))wide;
        assert narrow.Item1 == x;                         //! AssertionMightNotHold
    }

    public static void Compound(float f, double d)
        requires 0 <= f && f <= 1 && 0 <= d && d <= 1
    {
        float g = f;
        g += (float)d;
        assert g == f + (float)d;
        int i = 3;
        i = (int)(i * 1.5);
        assert i == 4;
        float h = 0;
        h = (float)(h + d);
        assert h == d;                                    //! AssertionMightNotHold
    }

    public static void CompoundConversion(int n, double d)
        requires 0 <= n && n <= 100 && 0 <= d && d <= 10
    {
        int i = n;
        i += (int)d;
        i = i * 1;
        byte b = 1;
        b *= 2;
        char c = 'a';
        double e = c;
        assert e == 97;
        e *= n;
        assert 0 <= e && e <= 9700;
        i *= 2;
        assert e == i;                                    //! AssertionMightNotHold
    }

    public static void CompoundTruncation(double d)
    {
        int i = 1;
        i += (int)(i + d);                                //! OverflowPossible
    }

    public static int Switched(double x)
        ensures x == 0 ==> result == 1
        ensures x == 2 ==> result == 1                    //! PostconditionMightNotHold
    {
        switch (x)
        {
            case 0.0: return 1;
            case 2.0: return 2;
            default: return 3;
        }
    }

    public static void Universal()
    {
        assert forall double x => !(x < x);
        assert forall double x => x == x;                 //! AssertionMightNotHold
    }

    public static void Measured(double x)
        requires x >= 0
        decreases x                                       //! NotSupportedInVerifiedCode
    {
        Measured(x);
    }

    public static pure double Half(double x)
        requires 0 <= x && x <= 10
        ensures 0 <= result && result <= 5
        => x / 2;

    public static void NotFalse(double x, float y)
    {
        double a = x * y + x - y;
        double b = -a;
        double c = b / 2;
        float d = (float)c;
        bool e = a < b || c <= d;
        assert false;                                     //! AssertionMightNotHold
    }

    public static void NotFalseConstants()
    {
        double a = 1E308;
        double b = double.MaxValue;
        double c = double.Epsilon;
        float d = float.MaxValue;
        float f = float.Epsilon;
        assert a < b && c > 0 && d > 1E38f && f > 0 && c < f;
        double g = a * 10 + b + c;
        assert false;                                     //! AssertionMightNotHold
    }
}
