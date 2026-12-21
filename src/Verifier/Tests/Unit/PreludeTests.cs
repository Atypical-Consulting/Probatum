// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Verifier.Smt;
using Xunit;

namespace Verifier.UnitTests;

/// <summary>
/// Each axiom of the prelude proves a fact that cannot be proved without it. The short names are the functions of the
/// sequences, sets, multisets and maps of integers.
/// </summary>
public class PreludeTests
{
    private const string Declarations =
        "(h Heap) (k Heap) (r Ref) (q Ref) (f Field) (g Field) (v Val) (i Int) (j Int) (n Int) (x Int) (y Int) (c Str) (d Closure) (e Closure) "
        + "(s Seq<Int>) (t Seq<Int>) (w Seq<Int>) (a Set<Int>) (b Set<Int>) (m Multiset<Int>) (o Multiset<Int>) (p Map<Int,Int>) (u Map<Int,Int>) (A Real) (B Real) (X Floating) (Y Floating)";

    /// <summary>The name of the axiom, the hypothesis and the conclusion.</summary>
    private static readonly (string Axiom, string Hypothesis, string Conclusion)[] s_facts =
    [
        ("heap.read_written", "true", "(= (heap.read (heap.write h r f v) r f) v)"),
        ("heap.read_other", "(not (= r q))", "(= (heap.read (heap.write h r f v) q f) (heap.read h q f))"),
        ("heap.allocated_written", "(heap.allocated h q)", "(heap.allocated (heap.write h r f v) q)"),
        ("heap.allocated_allocate", "true", "(heap.allocated (heap.allocate h r) r)"),
        ("heap.read_allocate", "true", "(= (heap.read (heap.allocate h r) q f) (heap.read h q f))"),
        ("array.length_range", "true", "(<= 0 (array.length r))"),
        ("unbox_box", "true", "(= (unbox<Int> (box<Int> x)) x)"),
        ("string.length_range", "true", "(<= 0 (string.length c))"),
        ("string.at_range", "true", "(<= (string.at c i) 65535)"),

        ("decimal.round_monotone", "(and (= (round A) A) (<= 0.0 B))", "(<= A (round (+ A B)))"),
        ("decimal.round_twice", "(= A (round (/ 1.0 3.0)))", "(= (round A) A)"),
        ("decimal.round_error", "(and (<= 0.0 A) (<= A 1000.0))", "(<= (round A) 1001.0)"),
        ("decimal.round_zero", "(<= 0.0 A)", "(<= 0.0 (round A))"),
        ("decimal.round_max", "(<= A 79228162514264337593543950335.0)", "(<= (round A) 79228162514264337593543950335.0)"),
        ("decimal.round_min", "(<= (- 79228162514264337593543950335.0) A)", "(<= (- 79228162514264337593543950335.0) (round A))"),
        ("decimal.round_scaled", "(and (<= 0 n) (<= n 1000) (= (* 100.0 A) (decimal.of_int<Real> n)))", "(= (round A) A)"),
        ("decimal.negate_value", "(= (round A) A)", "(= (round (decimal.negate<Real> A)) (- A))"),
        ("decimal.of_int_value", "(< 0 n)", "(<= 1.0 (decimal.of_int<Real> n))"),
        ("decimal.of_int_exact", "(and (<= 0 n) (<= n 1000) (<= A (decimal.of_int<Real> n)))", "(<= (round A) (decimal.of_int<Real> n))"),
        ("decimal.truncate_value", "(and (<= 2.5 A) (< A 3.0))", "(= (decimal.truncate<Real> A) 2)"),
        ("decimal.rem_value", "(= A 7.5)", "(= (decimal.rem<Real> A 2.0) 1.5)"),
        ("float.kind_values", "(and (not (= (float.kind<Floating> X) 0)) (not (= (float.kind<Floating> X) 1)) (not (= (float.kind<Floating> X) 2)))", "(= (float.kind<Floating> X) (- 1))"),
        ("float.max_value", "(<= A 1.0)", "(<= A (float.max<Floating> 32))"),
        ("float.value_range", "(= (float.kind<Floating> X) 0)", "(<= (float.value<Floating> X) (float.max<Floating> 64))"),
        ("float.round_monotone", "(and (= (float.round<Floating> 64 A) A) (<= 0.0 B))", "(<= A (float.round<Floating> 64 (+ A B)))"),
        ("float.round_twice", "(= A (float.round<Floating> 64 (/ 1.0 3.0)))", "(= (float.round<Floating> 64 A) A)"),
        ("float.round_error", "(and (<= 0.0 A) (<= A 1000.0))", "(<= (float.round<Floating> 32 A) 1001.0)"),
        ("float.round_zero", "(<= 0.0 A)", "(<= 0.0 (float.round<Floating> 32 A))"),
        ("float.round_single", "(= (float.round<Floating> 32 A) A)", "(= (float.round<Floating> 64 A) A)"),
        ("float.of_real_finite", "(and (<= 0.0 A) (<= A 1000.0))", "(= (float.kind<Floating> (float.of_real<Floating> 32 A)) 0)"),
        ("float.of_real_value", "(= (float.kind<Floating> (float.of_real<Floating> 64 A)) 1)", "(< 0.0 A)"),
        ("float.of_kind_value", "true", "(= (float.kind<Floating> (float.of_kind<Floating> 2)) 2)"),
        ("float.of_int_value", "(and (<= 0 n) (<= n 1000000000000000000))", "(= (float.kind<Floating> (float.of_int<Floating> 64 n)) 0)"),
        ("float.of_int_exact", "(= n 7)", "(= (float.value<Floating> (float.of_int<Floating> 32 n)) 7.0)"),
        ("float.to_single_value", "(= (float.kind<Floating> X) 2)", "(= (float.kind<Floating> (float.to_single<Floating> X)) 2)"),
        ("float.truncate_value", "(and (<= 2.5 (float.value<Floating> X)) (< (float.value<Floating> X) 3.0))", "(= (float.truncate<Floating> X) 2)"),
        ("float.negate_value", "(= (float.kind<Floating> X) 1)", "(= (float.kind<Floating> (float.negate<Floating> X)) (- 1))"),
        ("float.round_symmetric", "(and (= (float.kind<Floating> X) 0) (= (float.round<Floating> 32 (float.value<Floating> X)) (float.value<Floating> X)))", "(= (float.round<Floating> 32 (float.value<Floating> (float.negate<Floating> X))) (float.value<Floating> (float.negate<Floating> X)))"),
        ("float.add_value", "(= (float.kind<Floating> X) 2)", "(not (= (float.kind<Floating> (float.add<Floating> 64 X Y)) 0))"),
        ("float.subtract_value", "(= (float.kind<Floating> X) 2)", "(not (= (float.kind<Floating> (float.subtract<Floating> 64 X Y)) 0))"),
        ("float.multiply_value", "(= (float.kind<Floating> X) 2)", "(not (= (float.kind<Floating> (float.multiply<Floating> 64 X Y)) 0))"),
        ("float.divide_value", "(and (= (float.kind<Floating> X) 2) (= (float.kind<Floating> Y) 0) (= (float.value<Floating> Y) 2.0))", "(not (= (float.kind<Floating> (float.divide<Floating> 64 X Y)) 0))"),
        ("float.less_definition", "(float.less<Floating> X Y)", "(not (= (float.kind<Floating> X) 2))"),
        ("float.equal_definition", "(float.equal<Floating> X Y)", "(not (= (float.kind<Floating> X) 2))"),
        ("decimal.rem_exact", "(and (= (round A) A) (= (round B) B) (not (= B 0.0)))", "(= (round (decimal.rem<Real> A B)) (decimal.rem<Real> A B))"),

        ("sum.empty", "true", "(= (sum d 3 2) 0)"),
        ("sum.next", "(<= 0 n)", "(= (sum d 0 (+ n 1)) (+ (sum d 0 n) (closure.at d n)))"),
        ("sum.split", "(and (<= i n) (<= n j))", "(= (sum d i j) (+ (sum d i n) (sum d n j)))"),
        ("sum.unfold_value", "true", "(= (sum.unfold fuel.zero d i j) (sum d i j))"),
        ("sum.unfold_last", "true", "(= (sum.unfold (fuel.succ (fuel.succ fuel.zero)) d 0 2) (+ (closure.at d 0) (closure.at d 1)))"),
        ("sum.same_terms", "(forall ((z Int)) (! (= (closure.at d z) (closure.at e z)) :pattern ((closure.at d z))))", "(= (sum d i j) (sum e i j))"),
        ("sum.positive", "(forall ((z Int)) (! (<= 0 (closure.at d z)) :pattern ((closure.at d z))))", "(<= 0 (sum d i j))"),
        ("sum.bounded", "(and (<= 0 n) (forall ((z Int)) (! (<= (closure.at d z) 1) :pattern ((closure.at d z)))))", "(<= (sum d 0 n) n)"),
        ("min.below", "(and (<= 0 i) (< i n))", "(<= (min d 0 n) (closure.at d i))"),
        ("min.reached", "(and (< 0 n) (forall ((z Int)) (! (<= 5 (closure.at d z)) :pattern ((closure.at d z)))))", "(<= 5 (min d 0 n))"),
        ("min.last", "(and (< 0 n) (forall ((z Int)) (! (=> (= (+ z 1) n) (= (closure.at d z) 5)) :pattern ((closure.at d z)))))", "(<= (min d 0 n) 5)"),
        ("max.above", "(and (<= 0 i) (< i n))", "(<= (closure.at d i) (max d 0 n))"),
        ("max.reached", "(and (< 0 n) (forall ((z Int)) (! (<= (closure.at d z) 5) :pattern ((closure.at d z)))))", "(<= (max d 0 n) 5)"),
        ("max.last", "(and (< 0 n) (forall ((z Int)) (! (=> (= (+ z 1) n) (= (closure.at d z) 5)) :pattern ((closure.at d z)))))", "(<= 5 (max d 0 n))"),

        ("set.contains_empty", "true", "(not (in set.empty<Int> x))"),
        ("set.contains_add", "(in a y)", "(in (set.add<Int> a x) y)"),
        ("set.contains_added", "(= b (set.add<Int> a x))", "(exists ((z Int)) (! (in b z) :pattern ((in b z))))"),
        ("set.contains_union", "(in a x)", "(in (set.union<Int> a b) x)"),
        ("set.contains_intersection", "(in (set.intersection<Int> a b) x)", "(in b x)"),
        ("set.contains_difference", "(in (set.difference<Int> a b) x)", "(not (in b x))"),
        ("set.subset_definition", "(and (set.subset<Int> a b) (in a x))", "(in b x)"),
        ("set.equal_definition", "true", "(set.equal<Int> (set.union<Int> a b) (set.union<Int> b a))"),
        ("set.equal_extensional", "(set.equal<Int> a b)", "(= a b)"),
        ("set.count_positive", "true", "(<= 0 (set.count<Int> a))"),
        ("set.count_empty", "(= (set.count<Int> a) 0)", "(= a set.empty<Int>)"),
        ("set.count_not_empty", "(< 0 (set.count<Int> a))", "(exists ((z Int)) (! (in a z) :pattern ((in a z))))"),
        ("set.count_add", "(not (in a x))", "(= (set.count<Int> (set.add<Int> a x)) (+ (set.count<Int> a) 1))"),
        ("set.count_union", "true", "(<= (set.count<Int> (set.union<Int> a b)) (+ (set.count<Int> a) (set.count<Int> b)))"),
        ("set.count_difference", "true", "(<= (set.count<Int> (set.difference<Int> a b)) (set.count<Int> a))"),

        ("multiset.at_positive", "true", "(<= 0 (multiset.at<Int> m x))"),
        ("multiset.at_empty", "true", "(= (multiset.at<Int> multiset.empty<Int> x) 0)"),
        ("multiset.at_add", "true", "(< 0 (multiset.at<Int> (multiset.add<Int> m x) x))"),
        ("multiset.at_union", "true", "(= (multiset.at<Int> (multiset.union<Int> m o) x) (+ (multiset.at<Int> m x) (multiset.at<Int> o x)))"),
        ("multiset.at_intersection", "true", "(<= (multiset.at<Int> (multiset.intersection<Int> m o) x) (multiset.at<Int> o x))"),
        ("multiset.at_difference", "(= (multiset.at<Int> m x) 3)", "(<= (multiset.at<Int> (multiset.difference<Int> m o) x) 3)"),
        ("multiset.subset_definition", "(and (multiset.subset<Int> m o) (< 0 (multiset.at<Int> m x)))", "(< 0 (multiset.at<Int> o x))"),
        ("multiset.equal_definition", "true", "(multiset.equal<Int> (multiset.union<Int> m o) (multiset.union<Int> o m))"),
        ("multiset.equal_extensional", "(multiset.equal<Int> m o)", "(= m o)"),
        ("multiset.count_positive", "true", "(<= 0 (multiset.count<Int> m))"),
        ("multiset.count_empty", "true", "(= (multiset.count<Int> multiset.empty<Int>) 0)"),
        ("multiset.count_add", "true", "(= (multiset.count<Int> (multiset.add<Int> m x)) (+ (multiset.count<Int> m) 1))"),
        ("multiset.count_union", "true", "(= (multiset.count<Int> (multiset.union<Int> m o)) (+ (multiset.count<Int> m) (multiset.count<Int> o)))"),
        ("multiset.count_difference", "true", "(<= (multiset.count<Int> (multiset.difference<Int> m o)) (multiset.count<Int> m))"),

        ("seq.length_positive", "true", "(<= 0 (len s))"),
        ("seq.length_empty", "true", "(= (len seq.empty<Int>) 0)"),
        ("seq.length_unit", "true", "(= (len (seq.unit<Int> x)) 1)"),
        ("seq.length_concat", "true", "(= (len (seq.concat<Int> s t)) (+ (len s) (len t)))"),
        ("seq.length_update", "true", "(= (len (seq.update<Int> s i x)) (len s))"),
        ("seq.length_take", "(<= 5 (len s))", "(= (len (seq.take<Int> s 3)) 3)"),
        ("seq.length_drop", "(= 5 (len s))", "(= (len (seq.drop<Int> s 3)) 2)"),
        ("seq.at_unit", "true", "(= (at (seq.unit<Int> x) 0) x)"),
        ("seq.at_concat", "(= (len s) 3)", "(= (at (seq.concat<Int> s t) 1) (at s 1))"),
        ("seq.at_concat_right", "(and (< 0 (len t)) (= (at t 0) x) (= w (seq.concat<Int> s t)))", "(exists ((z Int)) (! (= (at w z) x) :pattern ((at w z))))"),
        ("seq.at_update", "(and (<= 0 i) (< i (len s)))", "(= (at (seq.update<Int> s i x) i) x)"),
        ("seq.at_take", "(<= 5 (len s))", "(= (at (seq.take<Int> s 3) 1) (at s 1))"),
        ("seq.at_drop", "(and (= 5 (len s)) (= (at (seq.drop<Int> s 3) 1) x))", "(exists ((z Int)) (! (= (at s z) x) :pattern ((at s z))))"),
        ("seq.at_drop_left", "(and (= 5 (len s)) (= (at s 4) x) (= w (seq.drop<Int> s 3)))", "(exists ((z Int)) (! (= (at w z) x) :pattern ((at w z))))"),
        ("seq.contains_definition", "(and (<= 0 i) (< i (len s)))", "(seq.contains<Int> s (at s i))"),
        ("seq.equal_definition", "true", "(seq.equal<Int> (seq.concat<Int> seq.empty<Int> s) s)"),
        ("seq.equal_extensional", "(seq.equal<Int> s t)", "(= s t)"),
        ("seq.empty_length", "(= (len s) 0)", "(= s seq.empty<Int>)"),
        ("seq.take_all", "(= n (len s))", "(= (seq.take<Int> s n) s)"),
        ("seq.drop_none", "true", "(= (seq.drop<Int> s 0) s)"),
        ("seq.take_update", "(and (= n 3) (< 5 (len s)))", "(= (seq.take<Int> (seq.update<Int> s 4 x) n) (seq.take<Int> s n))"),
        ("seq.take_update_inside", "(and (<= 0 i) (< i 3) (< 5 (len s)))", "(= (seq.take<Int> (seq.update<Int> s i x) 3) (seq.update<Int> (seq.take<Int> s 3) i x))"),
        ("seq.drop_update_inside", "(and (<= 3 i) (< i (len s)))", "(= (seq.drop<Int> (seq.update<Int> s i x) 3) (seq.update<Int> (seq.drop<Int> s 3) (- i 3) x))"),

        ("multiset.of_unit", "true", "(= (multiset.of<Int> (seq.unit<Int> x)) (multiset.add<Int> multiset.empty<Int> x))"),
        ("multiset.of_concat", "true", "(= (multiset.of<Int> (seq.concat<Int> s t)) (multiset.union<Int> (multiset.of<Int> s) (multiset.of<Int> t)))"),
        ("multiset.of_split", "(= (len s) 5)", "(= (multiset.union<Int> (multiset.of<Int> (seq.take<Int> s 2)) (multiset.of<Int> (seq.drop<Int> s 2))) (multiset.of<Int> s))"),
        ("multiset.of_update", "(and (<= 0 i) (< i (len s)) (= (at s i) y))", "(= (multiset.add<Int> (multiset.of<Int> (seq.update<Int> s i x)) y) (multiset.add<Int> (multiset.of<Int> s) x))"),
        ("multiset.of_contains", "(seq.contains<Int> s x)", "(< 0 (multiset.at<Int> (multiset.of<Int> s) x))"),
        ("multiset.of_count", "true", "(= (multiset.count<Int> (multiset.of<Int> s)) (len s))"),

        ("array.elements_length", "true", "(= (len (array.elements<Int> h r)) (array.length r))"),
        ("array.elements_at", "(= (array.length r) 3)", "(= (at (array.elements<Int> h r) 1) (unbox<Int> (heap.read h r (element 1))))"),
        ("array.elements_written", "(and (<= 0 i) (< i (array.length r)))", "(= (array.elements<Int> (heap.write h r (element i) (box<Int> x)) r) (seq.update<Int> (array.elements<Int> h r) i x))"),
        ("array.elements_frame", "(not (= r q))", "(= (array.elements<Int> (heap.write h r f v) q) (array.elements<Int> h q))"),

        ("map.keys_empty", "true", "(not (in (map.keys<Int,Int> map.empty<Int,Int>) x))"),
        ("map.keys_update", "true", "(in (map.keys<Int,Int> (map.update<Int,Int> p x y)) x)"),
        ("map.at_update", "true", "(= (map.at<Int,Int> (map.update<Int,Int> p x y) x) y)"),
        ("map.equal_definition", "(not (= x y))", "(map.equal<Int,Int> (map.update<Int,Int> (map.update<Int,Int> p x 1) y 2) (map.update<Int,Int> (map.update<Int,Int> p y 2) x 1))"),
        ("map.equal_extensional", "(map.equal<Int,Int> p u)", "(= p u)"),
    ];

    public static TheoryData<string> Axioms => [.. s_facts.Select(f => f.Axiom)];

    [Fact]
    public void EveryAxiomHasATest()
        => Assert.Equal(Prelude.Instance.AxiomNames.Order(), s_facts.Select(f => f.Axiom).Order());

    [Theory]
    [MemberData(nameof(Axioms))]
    public void AxiomIsNeeded(string axiom)
    {
        var (_, hypothesis, conclusion) = s_facts.Single(f => f.Axiom == axiom);
        var havocs = string.Concat(Declarations.Split(") (").Select(d => $"(havoc ({d.Trim('(', ')', ' ')}))"));
        var program = $"(program test (procedure test (block entry {havocs} (assume {expand(hypothesis)}) (assert 1 {expand(conclusion)}) (assert 2 false) (goto))))";

        Assert.Equal([(2, Outcome.Failed)], Solver.Check(program));
        Assert.Equal([(1, Outcome.Failed), (2, Outcome.Failed)], Solver.Check(program, excludedAxiom: axiom));

        static string expand(string text) => text.Replace("(len ", "(seq.length<Int> ").Replace("(at ", "(seq.at<Int> ").Replace("(in ", "(set.contains<Int> ").Replace("(round ", "(decimal.round<Real> ");
    }

    [Theory]
    [InlineData(7, 2, 3, 1)]
    [InlineData(-7, 2, -3, -1)]
    [InlineData(7, -2, -3, 1)]
    [InlineData(-7, -2, 3, -1)]
    [InlineData(-8, 2, -4, 0)]
    public void DivisionTruncatesTowardsZero(int left, int right, int quotient, int remainder)
    {
        Assert.Equal((quotient, remainder), (left / right, left % right));
        Assert.Empty(Solver.Check($"""
            (program test (procedure test (block entry
              (assert 1 (= (int.div {print(left)} {print(right)}) {print(quotient)}))
              (assert 2 (= (int.rem {print(left)} {print(right)}) {print(remainder)}))
              (goto))))
            """));

        static string print(int value) => value < 0 ? $"(- {-value})" : value.ToString();
    }

    [Fact]
    public void WrapIsTheArithmeticOfUnchecked()
        => Assert.Empty(Solver.Check("""
            (program test (procedure test (block entry
              (assert 1 (= (int.wrap 2147483648 (- 2147483648) 4294967296) (- 2147483648)))
              (assert 2 (= (int.wrap (- 1) 0 256) 255))
              (goto))))
            """));
}
