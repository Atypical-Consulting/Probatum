// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Numerics;
using Xunit;

namespace Verifier.UnitTests;

/// <summary>
/// The axioms about <c>decimal</c> suppose that every operator of the runtime rounds its exact result with the same function.
/// This is the definition of that function, compared with the runtime.
/// </summary>
public class DecimalTests
{
    private static readonly BigInteger s_max = (BigInteger.One << 96) - 1;

    /// <summary>The greatest scale for which the number fits, and the even neighbor in the middle. Null when no scale fits.</summary>
    private static (BigInteger Number, int Scale)? Round(BigInteger dividend, BigInteger divisor)
    {
        bool isNegative = dividend.Sign * divisor.Sign < 0;
        (dividend, divisor) = (BigInteger.Abs(dividend), BigInteger.Abs(divisor));
        for (int scale = 28; scale >= 0; scale--)
        {
            var number = BigInteger.DivRem(dividend * BigInteger.Pow(10, scale), divisor, out var remainder);
            int middle = (2 * remainder).CompareTo(divisor);
            if (middle > 0 || middle == 0 && !number.IsEven)
                number++;

            if (number <= s_max)
                return (isNegative ? -number : number, scale);
        }

        return null;
    }

    private static (BigInteger Number, BigInteger Power) Split(decimal value)
    {
        var bits = decimal.GetBits(value);
        var number = ((BigInteger)(uint)bits[2] << 64) | ((BigInteger)(uint)bits[1] << 32) | (uint)bits[0];
        return (value < 0 ? -number : number, BigInteger.Pow(10, (bits[3] >> 16) & 31));
    }

    /// <summary>Small numbers, prices, numbers near the maximum, and numbers near a change of scale.</summary>
    private static decimal Next(Random random)
    {
        var number = random.Next(5) switch
        {
            0 => random.Next(100),
            1 => random.NextInt64(),
            2 => s_max - random.Next(8),
            3 => BigInteger.Max(0, s_max / BigInteger.Pow(10, random.Next(1, 28)) + random.Next(-6, 7)),
            _ => new BigInteger(random.NextInt64()) * random.Next(),
        };
        var scale = (byte)(random.Next(3) == 0 ? random.Next(3) : random.Next(29));
        return new decimal((int)(uint)(number & uint.MaxValue), (int)(uint)((number >> 32) & uint.MaxValue), (int)(uint)(number >> 64), random.Next(2) == 0, scale);
    }

    [Theory]
    [InlineData('+')]
    [InlineData('-')]
    [InlineData('*')]
    [InlineData('/')]
    public void TheRuntimeRoundsTheExactResult(char kind)
    {
        var random = new Random(kind);
        for (int i = 0; i < 100_000; i++)
        {
            var (left, right) = (Next(random), Next(random));
            if (kind == '/' && right == 0)
                continue;

            var ((x, p), (y, q)) = (Split(left), Split(right));
            var (dividend, divisor) = kind switch
            {
                '+' => (x * q + y * p, p * q),
                '-' => (x * q - y * p, p * q),
                '*' => (x * y, p * q),
                _ => (x * q, y * p),
            };

            decimal? actual = null;
            try
            {
                actual = kind switch { '+' => left + right, '-' => left - right, '*' => left * right, _ => left / right };
            }
            catch (OverflowException)
            {
                // The obligation of the verifier excludes it.
                Assert.True(BigInteger.Abs(dividend) > s_max * BigInteger.Abs(divisor), $"{left} {kind} {right}");
            }

            var expected = Round(dividend, divisor);
            Assert.Equal(expected is null, actual is null);
            if (expected is var (number, scale) && actual is { } value)
            {
                var (n, power) = Split(value);
                Assert.True(n * BigInteger.Pow(10, scale) == number * power, $"{left} {kind} {right}");

                // The axiom decimal.round_error: |n / power - dividend / divisor| * 10^28 <= 1 + |dividend / divisor|.
                var error = BigInteger.Abs(n * divisor - dividend * power) * BigInteger.Pow(10, 28);
                Assert.True(error <= (BigInteger.Abs(divisor) + BigInteger.Abs(dividend)) * power, $"{left} {kind} {right}");
            }
        }
    }
}
