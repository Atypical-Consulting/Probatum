// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Probatum.Contracts;

// The contracts of Math and MathF. They are assumed, like the ones of Contracts.cs, and a project can replace each of them.
// DifferentialTests compares them to the runtime. The square root is the rounding of the exact one, which keeps the order:
// the bounds hold because 0, 1 and the value are numbers of the type. The difference between a value and the integer next to
// it is rounded too, so that it can be 1. The modes of MidpointRounding after the second one do not give the nearest number.
[assembly: ContractSource(""""
using System;

contracts for Math
{
    public static pure sbyte Abs(sbyte value)
        requires value != sbyte.MinValue otherwise OverflowException
        ensures result == (value >= 0 ? value : -value);

    public static pure short Abs(short value)
        requires value != short.MinValue otherwise OverflowException
        ensures result == (value >= 0 ? value : -value);

    public static pure int Abs(int value)
        requires value != int.MinValue otherwise OverflowException
        ensures result == (value >= 0 ? value : -value);

    public static pure long Abs(long value)
        requires value != long.MinValue otherwise OverflowException
        ensures result == (value >= 0 ? value : -value);

    public static pure decimal Abs(decimal value)
        ensures result == (value >= 0 ? value : -value);

    public static pure sbyte Max(sbyte val1, sbyte val2)
        ensures result == (val1 >= val2 ? val1 : val2);

    public static pure sbyte Min(sbyte val1, sbyte val2)
        ensures result == (val1 <= val2 ? val1 : val2);

    public static pure byte Max(byte val1, byte val2)
        ensures result == (val1 >= val2 ? val1 : val2);

    public static pure byte Min(byte val1, byte val2)
        ensures result == (val1 <= val2 ? val1 : val2);

    public static pure short Max(short val1, short val2)
        ensures result == (val1 >= val2 ? val1 : val2);

    public static pure short Min(short val1, short val2)
        ensures result == (val1 <= val2 ? val1 : val2);

    public static pure ushort Max(ushort val1, ushort val2)
        ensures result == (val1 >= val2 ? val1 : val2);

    public static pure ushort Min(ushort val1, ushort val2)
        ensures result == (val1 <= val2 ? val1 : val2);

    public static pure int Max(int val1, int val2)
        ensures result == (val1 >= val2 ? val1 : val2);

    public static pure int Min(int val1, int val2)
        ensures result == (val1 <= val2 ? val1 : val2);

    public static pure uint Max(uint val1, uint val2)
        ensures result == (val1 >= val2 ? val1 : val2);

    public static pure uint Min(uint val1, uint val2)
        ensures result == (val1 <= val2 ? val1 : val2);

    public static pure long Max(long val1, long val2)
        ensures result == (val1 >= val2 ? val1 : val2);

    public static pure long Min(long val1, long val2)
        ensures result == (val1 <= val2 ? val1 : val2);

    public static pure ulong Max(ulong val1, ulong val2)
        ensures result == (val1 >= val2 ? val1 : val2);

    public static pure ulong Min(ulong val1, ulong val2)
        ensures result == (val1 <= val2 ? val1 : val2);

    public static pure decimal Max(decimal val1, decimal val2)
        ensures result == (val1 >= val2 ? val1 : val2);

    public static pure decimal Min(decimal val1, decimal val2)
        ensures result == (val1 <= val2 ? val1 : val2);

    public static pure sbyte Clamp(sbyte value, sbyte min, sbyte max)
        requires min <= max otherwise ArgumentException
        ensures result == (value < min ? min : value > max ? max : value);

    public static pure byte Clamp(byte value, byte min, byte max)
        requires min <= max otherwise ArgumentException
        ensures result == (value < min ? min : value > max ? max : value);

    public static pure short Clamp(short value, short min, short max)
        requires min <= max otherwise ArgumentException
        ensures result == (value < min ? min : value > max ? max : value);

    public static pure ushort Clamp(ushort value, ushort min, ushort max)
        requires min <= max otherwise ArgumentException
        ensures result == (value < min ? min : value > max ? max : value);

    public static pure int Clamp(int value, int min, int max)
        requires min <= max otherwise ArgumentException
        ensures result == (value < min ? min : value > max ? max : value);

    public static pure uint Clamp(uint value, uint min, uint max)
        requires min <= max otherwise ArgumentException
        ensures result == (value < min ? min : value > max ? max : value);

    public static pure long Clamp(long value, long min, long max)
        requires min <= max otherwise ArgumentException
        ensures result == (value < min ? min : value > max ? max : value);

    public static pure ulong Clamp(ulong value, ulong min, ulong max)
        requires min <= max otherwise ArgumentException
        ensures result == (value < min ? min : value > max ? max : value);

    public static pure decimal Clamp(decimal value, decimal min, decimal max)
        requires min <= max otherwise ArgumentException
        ensures result == (value < min ? min : value > max ? max : value);

    public static pure int Sign(sbyte value)
        ensures result == (value > 0 ? 1 : value < 0 ? -1 : 0);

    public static pure int Sign(short value)
        ensures result == (value > 0 ? 1 : value < 0 ? -1 : 0);

    public static pure int Sign(int value)
        ensures result == (value > 0 ? 1 : value < 0 ? -1 : 0);

    public static pure int Sign(long value)
        ensures result == (value > 0 ? 1 : value < 0 ? -1 : 0);

    public static pure int Sign(decimal value)
        ensures result == (value > 0 ? 1 : value < 0 ? -1 : 0);

    public static pure int Sign(float value)
        requires !float.IsNaN(value) otherwise ArithmeticException
        ensures result == (value > 0 ? 1 : value < 0 ? -1 : 0);

    public static pure int Sign(double value)
        requires !double.IsNaN(value) otherwise ArithmeticException
        ensures result == (value > 0 ? 1 : value < 0 ? -1 : 0);

    public static pure decimal Floor(decimal d)
        ensures result % 1 == 0 && result <= d && d < result + 1;

    public static pure decimal Ceiling(decimal d)
        ensures result % 1 == 0 && d <= result && result < d + 1;

    public static pure decimal Truncate(decimal d)
        ensures result % 1 == 0
        ensures d >= 0 ==> 0 <= result && result <= d && d < result + 1
        ensures d <= 0 ==> d <= result && result <= 0 && result < d + 1;

    public static pure decimal Round(decimal d)
        ensures result % 1 == 0 && -0.5m <= result - d && result - d <= 0.5m
        ensures d >= 0 ==> result >= 0
        ensures d <= 0 ==> result <= 0;

    public static pure decimal Round(decimal d, int decimals)
        requires 0 <= decimals && decimals <= 28 otherwise ArgumentOutOfRangeException
        ensures -0.5m <= result - d && result - d <= 0.5m
        ensures decimals == 0 ==> result % 1 == 0
        ensures decimals >= 2 ==> -0.005m <= result - d && result - d <= 0.005m
        ensures d >= 0 ==> result >= 0
        ensures d <= 0 ==> result <= 0;

    public static pure decimal Round(decimal d, MidpointRounding mode)
        requires mode == MidpointRounding.ToEven || mode == MidpointRounding.AwayFromZero
        ensures result % 1 == 0 && -0.5m <= result - d && result - d <= 0.5m
        ensures d >= 0 ==> result >= 0
        ensures d <= 0 ==> result <= 0;

    public static pure decimal Round(decimal d, int decimals, MidpointRounding mode)
        requires 0 <= decimals && decimals <= 28 otherwise ArgumentOutOfRangeException
        requires mode == MidpointRounding.ToEven || mode == MidpointRounding.AwayFromZero
        ensures -0.5m <= result - d && result - d <= 0.5m
        ensures decimals == 0 ==> result % 1 == 0
        ensures decimals >= 2 ==> -0.005m <= result - d && result - d <= 0.005m
        ensures d >= 0 ==> result >= 0
        ensures d <= 0 ==> result <= 0;

    public static pure float Abs(float value)
        ensures float.IsNaN(value) ==> float.IsNaN(result)
        ensures !float.IsNaN(value) ==> result == (value >= 0 ? value : -value);

    public static pure float Max(float val1, float val2)
        ensures float.IsNaN(val1) || float.IsNaN(val2) ==> float.IsNaN(result)
        ensures !float.IsNaN(val1) && !float.IsNaN(val2) ==> result == (val1 >= val2 ? val1 : val2);

    public static pure float Min(float val1, float val2)
        ensures float.IsNaN(val1) || float.IsNaN(val2) ==> float.IsNaN(result)
        ensures !float.IsNaN(val1) && !float.IsNaN(val2) ==> result == (val1 <= val2 ? val1 : val2);

    public static pure double Abs(double value)
        ensures double.IsNaN(value) ==> double.IsNaN(result)
        ensures !double.IsNaN(value) ==> result == (value >= 0 ? value : -value);

    public static pure double Max(double val1, double val2)
        ensures double.IsNaN(val1) || double.IsNaN(val2) ==> double.IsNaN(result)
        ensures !double.IsNaN(val1) && !double.IsNaN(val2) ==> result == (val1 >= val2 ? val1 : val2);

    public static pure double Min(double val1, double val2)
        ensures double.IsNaN(val1) || double.IsNaN(val2) ==> double.IsNaN(result)
        ensures !double.IsNaN(val1) && !double.IsNaN(val2) ==> result == (val1 <= val2 ? val1 : val2);

    public static pure double Floor(double value)
        ensures double.IsNaN(value) ==> double.IsNaN(result)
        ensures double.IsInfinity(value) ==> result == value
        ensures double.IsFinite(value) ==> double.IsFinite(result) && result <= value && value - result <= 1;

    public static pure double Ceiling(double value)
        ensures double.IsNaN(value) ==> double.IsNaN(result)
        ensures double.IsInfinity(value) ==> result == value
        ensures double.IsFinite(value) ==> double.IsFinite(result) && value <= result && result - value <= 1;

    public static pure double Truncate(double value)
        ensures double.IsNaN(value) ==> double.IsNaN(result)
        ensures double.IsInfinity(value) ==> result == value
        ensures double.IsFinite(value) ==> double.IsFinite(result) && (value >= 0 ? 0 <= result && result <= value && value - result <= 1 : value <= result && result <= 0 && result - value <= 1);

    public static pure double Round(double value)
        ensures double.IsNaN(value) ==> double.IsNaN(result)
        ensures double.IsInfinity(value) ==> result == value
        ensures double.IsFinite(value) ==> double.IsFinite(result) && -0.5 <= result - value && result - value <= 0.5;

    public static pure double Sqrt(double value)
        ensures double.IsNaN(value) || value < 0 ==> double.IsNaN(result)
        ensures double.IsPositiveInfinity(value) ==> double.IsPositiveInfinity(result)
        ensures 0 <= value && double.IsFinite(value) ==> double.IsFinite(result) && 0 <= result
        ensures 0 <= value && value <= 1 ==> value <= result && result <= 1
        ensures 1 <= value && double.IsFinite(value) ==> 1 <= result && result <= value
        ensures 0 < value ==> 0 < result;
}

contracts for MathF
{
    public static pure float Abs(float value)
        ensures float.IsNaN(value) ==> float.IsNaN(result)
        ensures !float.IsNaN(value) ==> result == (value >= 0 ? value : -value);

    public static pure float Max(float val1, float val2)
        ensures float.IsNaN(val1) || float.IsNaN(val2) ==> float.IsNaN(result)
        ensures !float.IsNaN(val1) && !float.IsNaN(val2) ==> result == (val1 >= val2 ? val1 : val2);

    public static pure float Min(float val1, float val2)
        ensures float.IsNaN(val1) || float.IsNaN(val2) ==> float.IsNaN(result)
        ensures !float.IsNaN(val1) && !float.IsNaN(val2) ==> result == (val1 <= val2 ? val1 : val2);

    public static pure float Floor(float value)
        ensures float.IsNaN(value) ==> float.IsNaN(result)
        ensures float.IsInfinity(value) ==> result == value
        ensures float.IsFinite(value) ==> float.IsFinite(result) && result <= value && value - result <= 1;

    public static pure float Ceiling(float value)
        ensures float.IsNaN(value) ==> float.IsNaN(result)
        ensures float.IsInfinity(value) ==> result == value
        ensures float.IsFinite(value) ==> float.IsFinite(result) && value <= result && result - value <= 1;

    public static pure float Truncate(float value)
        ensures float.IsNaN(value) ==> float.IsNaN(result)
        ensures float.IsInfinity(value) ==> result == value
        ensures float.IsFinite(value) ==> float.IsFinite(result) && (value >= 0 ? 0 <= result && result <= value && value - result <= 1 : value <= result && result <= 0 && result - value <= 1);

    public static pure float Round(float value)
        ensures float.IsNaN(value) ==> float.IsNaN(result)
        ensures float.IsInfinity(value) ==> result == value
        ensures float.IsFinite(value) ==> float.IsFinite(result) && -0.5f <= result - value && result - value <= 0.5f;

    public static pure float Sqrt(float value)
        ensures float.IsNaN(value) || value < 0 ==> float.IsNaN(result)
        ensures float.IsPositiveInfinity(value) ==> float.IsPositiveInfinity(result)
        ensures 0 <= value && float.IsFinite(value) ==> float.IsFinite(result) && 0 <= result
        ensures 0 <= value && value <= 1 ==> value <= result && result <= 1
        ensures 1 <= value && float.IsFinite(value) ==> 1 <= result && result <= value
        ensures 0 < value ==> 0 < result;
}
"""")]
