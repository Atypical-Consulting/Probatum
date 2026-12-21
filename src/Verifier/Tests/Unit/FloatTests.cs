// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Verifier.Ivl;
using Xunit;
using Assert = Xunit.Assert;

namespace Verifier.UnitTests;

/// <summary>
/// The axioms of <c>double</c> and <c>float</c> in the prelude, compared with the runtime. <see cref="Round"/> is the function
/// <c>float.round</c>, written from its definition.
/// </summary>
public class FloatTests
{
    private static readonly double[] s_values =
    [
        0, -0.0, 1, -1, 0.1, 0.5, 1.5, 3, 1e15, 9007199254740992, 9007199254740994, 1e-300, -1e300, double.Epsilon, double.MaxValue, double.MinValue,
        float.Epsilon, float.MaxValue, float.MinValue, 3.4028235677973366e38, 16777216, 16777217,
        double.NaN, double.PositiveInfinity, double.NegativeInfinity,
    ];

    /// <summary>An exact number: the numerator and the denominator, which is positive.</summary>
    private readonly record struct Rational(BigInteger Numerator, BigInteger Denominator)
    {
        public static implicit operator Rational(BigInteger value) => new(value, 1);
        public static Rational operator +(Rational x, Rational y) => new(x.Numerator * y.Denominator + y.Numerator * x.Denominator, x.Denominator * y.Denominator);
        public static Rational operator -(Rational x) => new(-x.Numerator, x.Denominator);
        public static Rational operator -(Rational x, Rational y) => x + -y;
        public static Rational operator *(Rational x, Rational y) => new(x.Numerator * y.Numerator, x.Denominator * y.Denominator);
        public static Rational operator /(Rational x, Rational y) => new(x.Numerator * y.Denominator * y.Numerator.Sign, x.Denominator * BigInteger.Abs(y.Numerator));
        public int CompareTo(Rational other) => (this - other).Numerator.Sign;
        public Rational Abs() => new(BigInteger.Abs(Numerator), Denominator);
    }

    /// <summary>The text that the solver receives.</summary>
    private static Rational Exact(double value)
    {
        var text = ((Literal)Expr.Real(value)).Text;
        int point = text.IndexOf('.');
        return new(BigInteger.Parse(text.Remove(point, 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture), BigInteger.Pow(10, text.Length - point - 1));
    }

    private static Rational PowerOf2(int exponent) => exponent >= 0 ? BigInteger.One << exponent : new Rational(1, BigInteger.One << -exponent);

    /// <summary>The nearest multiple of the unit of the last bit, and the even one in the middle.</summary>
    private static Rational Round(int bits, Rational x)
    {
        if (x.Numerator.IsZero)
            return x;

        var (precision, smallest) = bits == 32 ? (24, -149) : (53, -1074);
        int exponent = (int)(BigInteger.Abs(x.Numerator).GetBitLength() - x.Denominator.GetBitLength());
        if (x.Abs().CompareTo(PowerOf2(exponent)) < 0)
            exponent--;

        var unit = PowerOf2(Math.Max(exponent - precision + 1, smallest));
        var scaled = x.Abs() / unit;
        var quotient = BigInteger.DivRem(scaled.Numerator, scaled.Denominator, out var remainder);
        int middle = (2 * remainder).CompareTo(scaled.Denominator);
        if (middle > 0 || middle == 0 && !quotient.IsEven)
            quotient++;

        return (Rational)(quotient * x.Numerator.Sign) * unit;
    }

    private static double Next(Random random)
        => random.Next(4) switch
        {
            0 => s_values[random.Next(s_values.Length)],
            1 => BitConverter.Int64BitsToDouble(random.NextInt64(long.MinValue, long.MaxValue)),
            2 => random.Next(-1000, 1000) / 8.0,
            _ => random.NextDouble() * Math.Pow(10, random.Next(-10, 40)),
        };

    private static int Kind(double value) => double.IsNaN(value) ? 2 : double.IsFinite(value) ? 0 : Math.Sign(value);

    /// <summary>The axioms float.of_real_finite and float.of_real_value, and that the rest of the machine is the exact rounding.</summary>
    private static void CheckResult(int bits, Rational exact, double actual)
    {
        var max = Exact(bits == 32 ? float.MaxValue : double.MaxValue);
        var rounded = Round(bits, exact);
        if (exact.Abs().CompareTo(max) <= 0)
            Assert.Equal(0, Kind(actual));

        if (Kind(actual) == 0)
            Assert.Equal(0, Exact(actual).CompareTo(rounded));
        else
            Assert.Equal(exact.Numerator.Sign, Kind(actual));

        // The axiom float.round_error, with its constants.
        var error = Exact(1e-40) + new Rational(bits == 32 ? 6 : 12, BigInteger.Pow(10, bits == 32 ? 8 : 17)) * exact.Abs();
        Assert.True((rounded - exact).Abs().CompareTo(error) <= 0);
        Assert.Equal(0, Round(bits, rounded).CompareTo(rounded));
        if (bits == 32)
            Assert.Equal(0, Round(64, rounded).CompareTo(rounded));
    }

    [Fact]
    public void TheLiteralsAreExact()
    {
        Assert.Equal("0.1000000000000000055511151231257827021181583404541015625", Expr.Real(0.1).ToString());
        Assert.Equal("(- 2.5)", Expr.Real(-2.5).ToString());
        Assert.Equal("0.0", Expr.Real(-0.0).ToString());
        Assert.Equal("16777216.0", Expr.Real(16777216.0).ToString());
        var random = new Random(0);
        for (int i = 0; i < 5_000; i++)
        {
            double value = Next(random);
            if (double.IsFinite(value))
                Assert.Equal(value, double.Parse(((Literal)Expr.Real(value)).Text, CultureInfo.InvariantCulture));
        }
    }

    [Theory]
    [InlineData('+')]
    [InlineData('-')]
    [InlineData('*')]
    [InlineData('/')]
    public void TheRuntimeRoundsTheExactResult(char kind)
    {
        var random = new Random(kind);
        for (int i = 0; i < 20_000; i++)
        {
            var (x, y) = (Next(random), Next(random));
            check(64, x, y, kind switch { '+' => x + y, '-' => x - y, '*' => x * y, _ => x / y });
            var (f, g) = ((float)x, (float)y);
            check(32, f, g, kind switch { '+' => f + g, '-' => f - g, '*' => f * g, _ => f / g });
        }

        void check(int bits, double x, double y, double actual)
        {
            if (Kind(x) == 0 && Kind(y) == 0)
            {
                if (kind == '/' && y == 0)
                    return;

                var (left, right) = (Exact(x), Exact(y));
                CheckResult(bits, kind switch { '+' => left + right, '-' => left - right, '*' => left * right, _ => left / right }, actual);
            }
            else if (kind != '/' || Kind(y) == 0 && y != 0)
            {
                Assert.NotEqual(0, Kind(actual));
            }
        }
    }

    [Fact]
    public void TheComparisonsFollowTheKinds()
    {
        foreach (double x in s_values)
        {
            Assert.Equal(Kind(x) == 2 ? 2 : -Kind(x), Kind(-x));
            foreach (double y in s_values)
            {
                bool areNumbers = Kind(x) == 0 && Kind(y) == 0;
                bool less = areNumbers ? Exact(x).CompareTo(Exact(y)) < 0 : Kind(x) != 2 && Kind(y) != 2 && Kind(x) < Kind(y);
                bool equal = areNumbers ? Exact(x).CompareTo(Exact(y)) == 0 : Kind(x) != 2 && Kind(x) == Kind(y);
                Assert.Equal(less, x < y);
                Assert.Equal(equal, x == y);
                Assert.Equal(less || equal, x <= y);

                // The components of the records, and the elements of the sets: two values of one kind and one number are the same.
                Assert.Equal(equal || Kind(x) == 2 && Kind(y) == 2, x.Equals(y));
            }
        }
    }

    [Fact]
    public void TheConversionsRound()
    {
        var random = new Random(0);
        for (int i = 0; i < 20_000; i++)
        {
            double value = Next(random);
            if (Kind(value) == 0)
                CheckResult(32, Exact(value), (float)value);
            else
                Assert.Equal(Kind(value), Kind((float)value));

            long number = random.NextInt64(long.MinValue, long.MaxValue) >> random.Next(64);
            check(number, number, (float)number);
            check((ulong)number, (ulong)number, (float)(ulong)number);
            check((int)number, (int)number, (float)(int)number);
            check((uint)number, (uint)number, (float)(uint)number);

            if (value > -9e18 && value < 9e18)
            {
                var exact = Exact(value);
                Assert.Equal(BigInteger.Divide(exact.Numerator, exact.Denominator), (long)value);
            }
        }

        // The axioms float.of_int_value and float.of_int_exact.
        static void check(BigInteger number, double wide, float narrow)
        {
            check(64, wide, 53, new(24, BigInteger.Pow(10, 17)));
            check(32, narrow, 24, new(12, BigInteger.Pow(10, 8)));

            void check(int bits, double actual, int precision, Rational error)
            {
                var exact = Exact(actual);
                Assert.Equal(0, Round(bits, exact).CompareTo(exact));
                Assert.True((exact - number).Abs().CompareTo(error * BigInteger.Abs(number)) <= 0);
                if (BigInteger.Abs(number) <= BigInteger.One << precision)
                    Assert.Equal(0, exact.CompareTo(number));
            }
        }
    }

    [Fact]
    public void TheLimitsAreTheOnesOfThePrelude()
    {
        using var reader = new System.IO.StreamReader(typeof(Verifier.Smt.SmtScript).Assembly.GetManifestResourceStream(typeof(Verifier.Smt.SmtScript).Assembly.GetManifestResourceNames().Single(n => n.EndsWith("Prelude.smt2", StringComparison.Ordinal)))!);
        var prelude = reader.ReadToEnd();
        Assert.Contains($"(= (float.max<T> 64) {Expr.Real(double.MaxValue)})", prelude);
        Assert.Contains($"(= (float.max<T> 32) {Expr.Real(float.MaxValue)})", prelude);
    }
}
