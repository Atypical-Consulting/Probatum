// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Verifier.Acceptance;

/// <summary>What remains of the contracts in the compiled code: the guards, and the metadata that the other assemblies read.</summary>
public sealed class EmitTests
{
    private static CSharpCompilation Compile(string name, string source, params MetadataReference[] references)
        => AcceptanceSuite.CreateCompilation(name, [(name + ".cs", SourceText.From(source, System.Text.Encoding.UTF8))], references, []);

    private static ImmutableArray<byte> Emit(CSharpCompilation compilation)
    {
        using var stream = new MemoryStream();
        using var debugInformation = new MemoryStream();
        var result = compilation.Emit(
            stream, debugInformation, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Empty(result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        return [.. stream.ToArray()];
    }

    private static Assembly Load(string source)
    {
        // The sources are compiled for a newer runtime than the one of the tests.
        var context = new AssemblyLoadContext(name: null, isCollectible: true);
        context.Resolving += (_, name) => Assembly.Load(name.Name!);
        return context.LoadFromStream(new MemoryStream([.. Emit(Compile("Emitted", source))]));
    }

    private static object? Invoke(Type type, string method, params object?[] arguments)
        => type.GetMethod(method)!.Invoke(null, BindingFlags.DoNotWrapExceptions, binder: null, arguments, culture: null);

    /// <summary>The errors of a project, as <c>line: name</c>.</summary>
    private static string[] GetErrors(CSharpCompilation compilation)
        =>
        [
            .. compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error)
                .OrderBy(d => d.Location.SourceSpan.Start).Select(d => $"{d.Location.GetLineSpan().StartLinePosition.Line + 1}: {(d.Id.StartsWith("FV", StringComparison.Ordinal) ? d.Descriptor.Title.ToString(null) : d.Id + " " + d.GetMessage(null))}"),
        ];

    [Fact]
    public void GuardsThrowTheDeclaredExceptions()
    {
        var assembly = Load("""
            #nullable enable
            public static partial class Guards
            {
                public static int Divide(int a, int b)
                    requires b != 0 otherwise DivideByZeroException
                    requires !(a == int.MinValue && b == -1) otherwise OverflowException
                    requires a != 12345
                    => a / b;

                public static int Max(int[] a)
                    requires a.Length > 0 otherwise ArgumentException
                    requires forall i in 0..a.Length => a[i] >= 0 otherwise InvalidOperationException
                    => a[0];

                public static partial int Half(int value)
                    requires value % 2 == 0 otherwise FormatException;

                public static partial int Half(int number) => number / 2;

                public static int Length(object? o)
                    requires o is string { Length: > 1 } otherwise ArgumentNullException
                    => 1;
            }

            public class Parent
            {
                public static int Count;

                [NotVerified]
                public Parent() { Count++; }
            }

            public class Child : Parent
            {
                public readonly int Size;

                [NotVerified]
                public Child(int size)
                    requires size > 0 otherwise ArgumentOutOfRangeException
                {
                    Size = size;
                }
            }
            """);

        var guards = assembly.GetType("Guards")!;
        Assert.Equal(3, Invoke(guards, "Divide", 7, 2));
        Assert.Throws<DivideByZeroException>(() => Invoke(guards, "Divide", 7, 0));
        Assert.Throws<OverflowException>(() => Invoke(guards, "Divide", int.MinValue, -1));
        Assert.Equal(12345, Invoke(guards, "Divide", 12345, 1));

        Assert.Equal(1, Invoke(guards, "Max", [new[] { 1, 2 }]));
        Assert.Throws<ArgumentException>(() => Invoke(guards, "Max", [Array.Empty<int>()]));
        Assert.Throws<InvalidOperationException>(() => Invoke(guards, "Max", [new[] { 1, -2 }]));

        Assert.Equal(4, Invoke(guards, "Half", 8));
        Assert.Throws<FormatException>(() => Invoke(guards, "Half", 7));

        Assert.Equal(1, Invoke(guards, "Length", "abc"));
        Assert.Throws<ArgumentNullException>(() => Invoke(guards, "Length", "a"));

        var child = assembly.GetType("Child")!;
        var exception = Assert.Throws<TargetInvocationException>(() => Activator.CreateInstance(child, 0));
        Assert.IsType<ArgumentOutOfRangeException>(exception.InnerException);
        Assert.Equal(1, child.BaseType!.GetField("Count")!.GetValue(null));
    }

    [Fact]
    public void InterpolatedStringsKeepTheirText()
    {
        var assembly = Load("""
            #nullable enable
            public static class Texts
            {
                public static string Describe(string? name, int count, bool isOpen) => $"{name}: {count}, {isOpen}";
            }
            """);

        Assert.Equal("a: 3, True", Invoke(assembly.GetType("Texts")!, "Describe", "a", 3, true));
        Assert.Equal(": 3, False", Invoke(assembly.GetType("Texts")!, "Describe", null, 3, false));
    }

    [Fact]
    public void LocalFunctionsAreErasedLikeTheirMember()
    {
        var assembly = Load("""
            public static class Local
            {
                public static int Sum(int n)
                    requires 0 <= n && n <= 100
                    ensures result == 2 * n
                {
                    int sum = 0;
                    ghost int calls = 0;
                    void Count(int limit)
                    {
                        int start = sum;
                        while (limit > 0)
                            invariant 0 <= limit && limit <= old(limit)
                            invariant sum == start + old(limit) - limit
                        {
                            sum++;
                            limit--;
                        }
                        assert limit == 0;
                        calls = calls + 1;
                    }
                    Count(n);
                    Count(n);
                    assert calls == 2;
                    return sum;
                }
            }
            """);

        Assert.Equal(14, Invoke(assembly.GetType("Local")!, "Sum", 7));
    }

    [Fact]
    public async Task AsynchronousMembersKeepTheirBehavior()
    {
        var assembly = Load("""
            using System.Threading.Tasks;
            public static class Later
            {
                public static async Task<int> Half(int n)
                    requires n >= 0 otherwise ArgumentException
                    ensures 2 * result <= n
                {
                    int half = 0;
                    ghost int start = n;
                    while (n >= 2)
                        invariant 0 <= n && 2 * half + n == start
                    {
                        n -= 2;
                        half += await One();
                    }
                    assert n >= 0;
                    return half;
                }

                public static async ValueTask<int> One() ensures result == 1 => 1;
            }
            """);

        Assert.Equal(3, await (Task<int>)Invoke(assembly.GetType("Later")!, "Half", 7)!);

        // The guard is a part of the body: the task contains its exception.
        await Assert.ThrowsAsync<ArgumentException>(() => (Task<int>)Invoke(assembly.GetType("Later")!, "Half", -1)!);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheContractOfATaskIsKnownInAnotherAssembly(bool isCompiled)
    {
        var library = Compile("AsyncLibrary", """
            using System.Threading.Tasks;
            public class Clock
            {
                public int Ticks;
                public async Task<int> Next() ensures result == 1 => 1;
            }
            """);
        Assert.Empty(GetErrors(library));
        Assert.Equal(["9: AssertionMightNotHold"], GetErrors(Compile("AsyncClient", """
            using System.Threading.Tasks;
            public static class Client
            {
                public static async Task Run(Clock clock)
                {
                    int ticks = clock.Ticks;
                    int next = await clock.Next();
                    assert next == 1;
                    assert clock.Ticks == ticks;
                }
            }
            """, Reference(library, isCompiled))));
    }

    [Fact]
    public void IteratorsKeepTheirBehavior()
    {
        var assembly = Load("""
            using System.Collections.Generic;
            public static class Numbers
            {
                public static IEnumerable<int> Odd(int count)
                    requires 0 <= count && count < 100 otherwise ArgumentException
                    ensures result.Length == count
                {
                    ghost integer start = result.Length;
                    for (int k = 0; k < count; k++)
                        invariant 0 <= k && k <= count && result.Length == k
                    {
                        yield return 2 * k + 1;
                        assert result[k] == 2 * k + 1;
                    }
                }
            }
            """);

        Assert.Equal([1, 3, 5], (IEnumerable<int>)Invoke(assembly.GetType("Numbers")!, "Odd", 3)!);

        // The guard is a part of the body, which begins with the iteration.
        var numbers = (IEnumerable<int>)Invoke(assembly.GetType("Numbers")!, "Odd", -1)!;
        Assert.Throws<ArgumentException>(() => numbers.First());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheContractOfASpanIsKnownInAnotherAssembly(bool isCompiled)
    {
        const string Source = """
            using System;
            public static class Buffers
            {
                public static void Reset(Span<int> s, int count)
                    requires 0 <= count && count <= s.Length otherwise ArgumentException
                    modifies s.Slice(0, count)
                    ensures forall i in 0..count => s[i] == 0
                {
                    s.Slice(0, count).Clear();
                }

                public static int Guarded()
                {
                    Span<int> s = stackalloc int[] { 7, 8 };
                    Reset(s, 1);
                    return s[0] + s[1];
                }
            }
            """;
        Assert.Equal(8, Invoke(Load(Source).GetType("Buffers")!, "Guarded"));
        var library = Compile("SpanLibrary", Source);
        Assert.Empty(GetErrors(library));
        Assert.Equal(["10: AssertionMightNotHold"], GetErrors(Compile("SpanClient", """
            using System;
            public static class Client
            {
                public static void Run()
                {
                    int[] a = [1, 2, 3];
                    Buffers.Reset(a, 2);
                    assert a[1] == 0;
                    assert a[2] == 3;
                    assert a[0] == 1;
                }
            }
            """, Reference(library, isCompiled))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheContractOfAnIteratorIsKnownInAnotherAssembly(bool isCompiled)
    {
        var library = Compile("IteratorLibrary", """
            using System.Collections.Generic;
            public static class Numbers
            {
                public static IEnumerable<int> Two() ensures result.Length == 2 && result[0] == 4
                {
                    yield return 4;
                    yield return 5;
                }
            }
            """);
        Assert.Empty(GetErrors(library));
        Assert.Equal(["13: AssertionMightNotHold"], GetErrors(Compile("IteratorClient", """
            public static class Client
            {
                public static void Run()
                {
                    int count = 0;
                    foreach (int value in Numbers.Two())
                        ghost index i
                        invariant count == i
                    {
                        assert i == 0 ==> value == 4;
                        count++;
                    }
                    assert count == 3;
                }
            }
            """, Reference(library, isCompiled))));
    }

    /// <summary>The compiler uses the handler of the project when there is one: its code is not known.</summary>
    [Fact]
    public void AnInterpolatedStringHandlerOfTheProjectIsNotTrusted()
        => Assert.Equal(["4: NotSupportedInVerifiedCode"], GetErrors(Compile("Handler", """
            #nullable enable
            public static class Texts
            {
                public static string Describe(int count) => $"{count}";
            }

            namespace System.Runtime.CompilerServices
            {
                [NotVerified]
                public struct DefaultInterpolatedStringHandler
                {
                    public DefaultInterpolatedStringHandler(int literalLength, int formattedCount) { }
                    public void AppendLiteral(string value) { }
                    public void AppendFormatted<T>(T value) => throw new Exception();
                    public string ToStringAndClear() => null!;
                }
            }
            """)));

    [Fact]
    public void GuardsAreCompiledCode()
    {
        // The ghost state does not exist, the arithmetic is the one of the machine, and the exception must be created.
        Assert.Equal(
            ["5: GhostInCompiledCode", "8: OverflowPossible", "13: ContractSyntaxError", "16: ContractSyntaxError"],
            GetErrors(Compile("Guards", """
                public class Guards
                {
                    private ghost int _model;
                    private void Ghost()
                        requires _model > 0 otherwise ArgumentException { }

                    public static void Overflow(int a, int b)
                        requires a + b > 0 otherwise ArgumentException { }

                    public static void Fine(int a, int b) requires a + b > 0 { }

                    public static void Exception(int a)
                        requires a > 0 otherwise ObjectDisposedException { }

                    public static void Variable(object a)
                        requires a is string s && s.Length > 0 otherwise ArgumentException { }
                }
                """)).Select(e => e.Split(" Malformed")[0].Replace("CS9900", "ContractSyntaxError")));
    }

    [Fact]
    public void GhostCodeIsErased()
    {
        var assembly = Load("""
            public interface IBag
            {
                ghost seq<int> Model { get; }
                int Size { get; }
            }

            public class Bag : IBag
            {
                public ghost seq<int> Model { get; private set; } = [];
                public ghost int Total = 5;
                private int _size = 1;

                public int Size => _size;
                public pure seq<int> Copy() => Model;
                public pure bool IsSmall() => _size < 10;
                public ghost void Touch() modifies this { Total = 6; }
                public static lemma void Nothing() ensures 1 + 1 == 2 { }

                public int Add(int x)
                    requires 0 <= x && x < 100
                    modifies this
                    ensures result == x + 1
                {
                    ghost int before = x;
                    Model = Model + [x];
                    Touch();
                    Nothing();
                    assert before == x;
                    int n = 0;
                    while (n < x)
                        invariant 0 <= n && n <= x
                    {
                        n++;
                    }
                    return n + 1;
                }
            }
            """);

        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        Assert.Equal([".ctor", "Add", "IsSmall", "Size", "_size", "get_Size"], assembly.GetType("Bag")!.GetMembers(All).Select(m => m.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["Size", "get_Size"], assembly.GetType("IBag")!.GetMembers(All).Select(m => m.Name).Order(StringComparer.Ordinal));

        var type = assembly.GetType("Bag")!;
        Assert.Equal(5, type.GetMethod("Add")!.Invoke(Activator.CreateInstance(type), [4]));
    }

    [Fact]
    public void AGhostMemberCannotImplementACompiledOne()
        => Assert.Equal(
            ["9: GhostInCompiledCode", "10: GhostInCompiledCode"],
            GetErrors(Compile("Erased", """
                public interface IShape
                {
                    pure bool IsValid();
                }

                public class Shape : IShape
                {
                    private ghost int _model;
                    public pure bool IsValid() => _model == 0;
                    public override pure string ToString() => _model == 0 ? "a" : "b";
                }
                """)));

    [Fact]
    public void QuantifiersAreLoops()
    {
        var type = Load("""
            [NotVerified]
            public static class Loops
            {
                public static bool Sorted(int[] a) => forall i in 0..a.Length, j in i + 1..a.Length => a[i] <= a[j];
                public static bool Has(int[] a, int x) => exists i in 0..a.Length => a[i] == x;
                public static int Sum(int[] a) => (int)(sum i in 0..a.Length => a[i]);
                public static int Count(int[] a, int x) => (int)(count i in 0..a.Length => a[i] == x);
                public static int Min(int[] a) => (min i in 0..a.Length => a[i]);
                public static int Max(int[] a) => (max i in 0..a.Length => a[i]);
            }
            """).GetType("Loops")!;

        int[] values = [3, 5, 5, 9];
        Assert.Equal(true, Invoke(type, "Sorted", values));
        Assert.Equal(false, Invoke(type, "Sorted", [new[] { 3, 5, 4 }]));
        Assert.Equal(true, Invoke(type, "Sorted", [Array.Empty<int>()]));
        Assert.Equal(true, Invoke(type, "Has", values, 9));
        Assert.Equal(false, Invoke(type, "Has", values, 4));
        Assert.Equal(22, Invoke(type, "Sum", values));
        Assert.Equal(2, Invoke(type, "Count", values, 5));
        Assert.Equal(3, Invoke(type, "Min", values));
        Assert.Equal(9, Invoke(type, "Max", values));
        Assert.Throws<InvalidOperationException>(() => Invoke(type, "Min", [Array.Empty<int>()]));
    }

    /// <summary>The same project is read from its compiled assembly, and from its sources like in an editor.</summary>
    private static MetadataReference Reference(CSharpCompilation library, bool isCompiled)
        => isCompiled ? MetadataReference.CreateFromImage(Emit(library)) : library.ToMetadataReference();

    [Theory, InlineData(true), InlineData(false)]
    public void ContractsCrossTheAssemblies(bool isCompiled)
    {
        var library = Compile("Library", """
            #nullable enable
            using Number = System.Int32;

            namespace Shared
            {
                type Positive = int n where n > 0;

                public static class Calculator
                {
                    public static int Divide(Number a, Positive b)
                        requires a >= 0 otherwise ArgumentException // a comment
                        ensures result >= 0 && result <= a
                        => a / b;

                    public static pure int Square(int x)
                        requires 0 <= x && x <= 1000
                        ensures result == x * x
                        => x * x;

                    public static void Fail()
                        throws InvalidOperationException
                        => throw new InvalidOperationException();

                    [NotVerified]
                    public static void Unknown() { }

                    public static Positive One() => 1;

                    public static void Swap(ref int a, ref int b)
                        ensures a == old(b) && b == old(a)
                    {
                        int t = a;
                        a = b;
                        b = t;
                    }
                }

                public class Counter
                {
                    private int _hidden;
                    public int Value { get; private set; }
                    public string Name { get; } = "counter";
                    public Positive Step { get; set; } = 1;
                    invariant Value >= 0;

                    public pure bool IsFull() ensures result == (Value == 10) => Value == 10;

                    public void Increment()
                        requires !IsFull()
                        requires Value < 10
                        modifies this
                        ensures Value == old(Value) + 1
                    {
                        Value++;
                        _hidden = 1;
                    }
                }

                public class Bag<T>
                {
                    public ghost set<int> Keys = [];
                    public ghost int Version { get; private set; }
                    private int _last;
                    public ghost pure bool Has(int key) ensures result == (key in Keys) => key in Keys;
                    public ghost pure int Last ensures result >= 0 => _last >= 0 ? _last : 0;

                    public class Cursor
                    {
                        public static pure int Zero(T[] items) ensures result == 0 => 0;
                    }

                    public void Add(int key)
                        requires !Has(key)
                        modifies this
                        ensures Keys == old(Keys) + [key]
                        ensures Version == old(Version) + 1
                    {
                        Version = Version + 1;
                        Keys = Keys + [key];
                    }
                }
            }
            """);

        Assert.Equal(
            [
                "12: SubsetConstraintViolation",
                "13: PreconditionMightNotHold",
                "14: UndeclaredException",
                "15: AssertionMightNotHold",
                "20: MissingContract",
                "29: SubsetConstraintViolation",
                // Nothing says that the two counters own different objects.
                "32: InvariantMightNotHoldOnExit",
                "34: AssertionMightNotHold",
                "43: PreconditionMightNotHold",
                "46: AssertionMightNotHold",
                "48: AssertionMightNotHold",
            ],
            GetErrors(Compile("Client", """
                #nullable enable
                using Shared;
                public static class Client
                {
                    public static void Use(int a, int b)
                        requires 0 < b && b < 10
                        requires 0 <= a
                    {
                        assert Calculator.Square(3) == 9;
                        int q = Calculator.Divide(a, b);
                        assert q <= a;
                        Calculator.Divide(a, b - 5);
                        if (a == 1) { Calculator.Divide(-1, b); return; }
                        if (a == 0) { Calculator.Fail(); }
                        assert Calculator.Square(b) == 4;
                        Calculator.Swap(ref a, ref b);
                        assert a > 0;
                    }

                    public static void Missing() { Calculator.Unknown(); }

                    public static void Count(Counter c)
                        requires c.Value == 8
                        modifies c
                    {
                        int length = c.Name.Length;
                        c.Increment();
                        assert c.Value == 9;
                        c.Step = -1;
                    }

                    public static void Other(Counter c, Counter d) requires c.Value < 5 && !c.IsFull() modifies c
                    {
                        c.Increment(); assert d.Value == old(d.Value);
                    }

                    public static void Fill(Bag<string> bag, string[] items)
                        requires bag.Keys == []
                        modifies bag
                    {
                        bag.Add(1);
                        bag.Add(2);
                        if (items.Length == 0) { bag.Add(1); return; }
                        assert Bag<string>.Cursor.Zero(items) == 0;
                        ghost int last = bag.Last;
                        assert last >= 0; assert last > 0;
                        bag.Add(3);
                        assert bag.Last == last;
                    }
                }
                """, Reference(library, isCompiled))));
    }

    [Theory, InlineData(true), InlineData(false)]
    public void DatatypesCrossTheAssemblies(bool isCompiled)
    {
        var library = Compile("Library", """
            #nullable enable
            public closed record Tree
            {
                public sealed record Leaf : Tree;
                public sealed record Node(Tree Left, int Value, Tree Right) : Tree;

                public static pure int Size(Tree tree)
                    ensures result >= 0
                    ensures tree is Leaf ==> result == 0
                    decreases tree
                    => tree switch { Leaf => 0, Node(var left, _, var right) => Cap(Size(left)), _ => 0 };

                private static pure int Cap(int n) requires n >= 0 ensures result >= 0 => n;
            }
            """);

        Assert.Equal(
            ["12: MatchNotExhaustive", "14: AssertionMightNotHold"],
            GetErrors(Compile("Client", """
                #nullable enable
                public static class Client
                {
                    public static pure integer Sum(Tree tree)
                        decreases tree
                        => tree switch { Tree.Leaf => 0, Tree.Node(var left, var value, var right) => Sum(left) + value + Sum(right) };

                    public static void Use(Tree tree)
                    {
                        assert Sum(new Tree.Node(new Tree.Leaf(), 3, new Tree.Leaf())) == 3;
                        assert Tree.Size(new Tree.Leaf()) == 0;
                        int n = tree switch { Tree.Leaf => 0 };
                        assert new Tree.Node(tree, 1, tree) != new Tree.Node(tree, 2, tree);
                        assert Tree.Size(tree) == 1;
                    }
                }
                """, Reference(library, isCompiled))));
    }

    [Theory, InlineData(true), InlineData(false)]
    public void UnionsCrossTheAssemblies(bool isCompiled)
    {
        var library = Compile("Library", """
            #nullable enable
            public sealed record NotReady(int MissingDays);
            public sealed record Reading(decimal Value);
            public union Rsi(NotReady, Reading);

            public static class Indicator
            {
                public static Rsi At(int days)
                    requires 0 <= days
                    ensures days >= 15 ==> result is Reading
                    => days < 15 ? new NotReady(15 - days) : new Reading(50m);
            }
            """);

        Assert.Equal(
            ["6: MatchNotExhaustive", "14: AssertionMightNotHold", "19: NotSupportedInVerifiedCode", "21: NotSupportedInVerifiedCode"],
            GetErrors(Compile("Client", """
                #nullable enable
                public static class Client
                {
                    public static bool IsReady(Rsi r) => r switch { NotReady => false, Reading => true };

                    public static bool Forgot(Rsi r) => r switch { NotReady => false };

                    public static void Use()
                    {
                        Rsi r = new Reading(2m);
                        assert r is Reading;
                        Rsi s = new Rsi(new NotReady(3));
                        assert s is NotReady;
                        assert r is NotReady;
                        Rsi a = Indicator.At(20);
                        assert a is Reading;
                    }

                    public static Rsi Empty() => default(Rsi);

                    public static object? Content(Rsi r) => r.Value;
                }
                """, Reference(library, isCompiled))));
    }

    /// <summary>The metadata do not tell a <c>union</c> declaration from a custom union: only the mark that the compiler writes does.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void ACustomUnionOfAnotherAssemblyIsNotAUnionDeclaration(bool isCompiled)
    {
        var library = Compile("Library", """
            #nullable enable
            [NotVerified, System.Runtime.CompilerServices.Union]
            public struct Boxed : System.Runtime.CompilerServices.IUnion
            {
                public Boxed(string s) => Value = s;

                public object? Value { get; }
            }
            """);

        Assert.Equal(
            ["4: NotSupportedInVerifiedCode", "6: NotSupportedInVerifiedCode"],
            GetErrors(Compile("Client", """
                #nullable enable
                public static class Client
                {
                    public static Boxed Make() => "a";

                    public static bool Is(Boxed b) => b is string;
                }
                """, Reference(library, isCompiled))));
    }

    [Theory, InlineData(true), InlineData(false)]
    public void HiddenInvariantsStayTrue(bool isCompiled)
    {
        var library = Compile("Library", """
            #nullable enable
            public class Account
            {
                public int Balance { get; set; }
                protected int Limit;
                invariant Balance >= 0;
                invariant Limit >= 0;

                public Account() ensures Balance == 0 { }
                public pure int Get() ensures result == Balance => Balance;
                public virtual void Deposit(int amount)
                    requires 0 < amount && amount <= 10 && Balance < 100
                    modifies this
                    ensures Balance == old(Balance) + amount
                {
                    Balance += amount;
                }
            }
            """);

        Assert.Equal(
            ["12: InvariantMightNotHoldAtCall", "18: InvariantMightNotHoldOnExit"],
            GetErrors(Compile("Client", """
                #nullable enable
                public static class Client
                {
                    public static void Use()
                    {
                        var account = new Account();
                        account.Deposit(5);
                        assert account.Get() == 5;
                        var other = new Account();
                        other.Deposit(1);
                        assert account.Balance == 5;
                        account.Balance = -1; account.Get();
                    }
                }

                public class Special : Account
                {
                    public void Reset()
                        modifies this { Limit = -5; }
                }
                """, Reference(library, isCompiled))));
    }

    /// <summary>The library calls the override, which calls the library: only the project of the override can see it.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void RecursionThroughAnotherAssemblyMustDecrease(bool isCompiled)
    {
        var library = Compile("Library", """
            #nullable enable
            public abstract class Shape
            {
                public abstract pure int Area(int n) requires n >= 0;
                public static pure int Call(Shape shape, int n) requires n >= 0 reads shape ensures result == shape.Area(n) => shape.Area(n);
                public static pure int Plain(int n) => 0;
            }
            """);

        Assert.Equal(
            ["4: TerminationMightFail"],
            GetErrors(Compile("Client", """
                #nullable enable
                public class Bad : Shape
                {
                    public override pure int Area(int n) => Call(this, n) == 0 ? 1 : 0;
                }

                public class Good : Shape
                {
                    public override pure int Area(int n) => Plain(n) == 0 ? 1 : 0;
                }
                """, Reference(library, isCompiled))));
    }

    /// <summary>Without its private field, the frame of the method is not known.</summary>
    [Fact]
    public void AnUnreadableContractIsNotIgnored()
    {
        var library = Compile("Library", """
            #nullable enable
            public class Box
            {
                private int[] _items = [1];
                public int First;
                public void Clear() requires _items.Length > 0 { }
                public void Set()
                    modifies _items
                {
                    if (_items.Length > 0) { _items[0] = 1; }
                }
            }
            """.Replace("requires _items.Length > 0 ", ""));

        Assert.Equal(
            ["6: NotSupportedInVerifiedCode"],
            GetErrors(Compile("Client", """
                public static class Client
                {
                    public static void Use(Box box)
                    {
                        box.Clear();
                        box.Set();
                    }
                }
                """, Reference(library, isCompiled: true))));
    }

    [Fact]
    public void AnalyzersSeeTheSpecificationAsOpaqueNodes()
    {
        // The .NET analyzers run on every build of a new project: they ask for the operations and the control flow graph of each
        // body, which must not fail on the statements of the specification language.
        var compilation = Compile("Analyzed", """
            public class Counter
            {
                private int _n;

                public int Count(int x)
                    requires 0 <= x && x < 100
                    modifies this
                    ensures result == x
                {
                    ghost int before = x;
                    assume before == x;
                    int n = 0;
                    while (n < x)
                        invariant 0 <= n && n <= x
                        decreases x - n
                    {
                        n++;
                    }
                    assert n == before;
                    _n = n;
                    return n;
                }
            }
            """);
        Assert.Empty(GetErrors(compilation));

        var analyzer = new OperationAnalyzer();
        var diagnostics = new Microsoft.CodeAnalysis.Diagnostics.CompilationWithAnalyzers(
            compilation, [analyzer], (Microsoft.CodeAnalysis.Diagnostics.AnalyzerOptions?)null).GetAllDiagnosticsAsync().GetAwaiter().GetResult();

        Assert.DoesNotContain(diagnostics, d => d.Id == "AD0001");
        Assert.True(analyzer.Graphs > 0);
    }

    [Microsoft.CodeAnalysis.Diagnostics.DiagnosticAnalyzer(LanguageNames.CSharp)]
    private sealed class OperationAnalyzer : Microsoft.CodeAnalysis.Diagnostics.DiagnosticAnalyzer
    {
        public int Graphs;

        // The driver skips an analyzer that reports nothing, so this one declares a diagnostic that it never reports.
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
            [new DiagnosticDescriptor("TEST0001", "Operations", "Operations", "Test", DiagnosticSeverity.Warning, isEnabledByDefault: true)];

        public override void Initialize(Microsoft.CodeAnalysis.Diagnostics.AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(Microsoft.CodeAnalysis.Diagnostics.GeneratedCodeAnalysisFlags.None);
            context.RegisterOperationBlockAction(c =>
            {
                foreach (var block in c.OperationBlocks)
                {
                    _ = Microsoft.CodeAnalysis.Operations.OperationExtensions.Descendants(block).Count();
                    _ = c.GetControlFlowGraph(block).Blocks.Length;
                    System.Threading.Interlocked.Increment(ref Graphs);
                }
            });
        }
    }

    [Fact]
    public void AnUndeclaredExceptionIsNamedByItsOwnType()
    {
        var compilation = Compile("Undeclared", """
            public static class Shapes
            {
                public static int Sides(int kind)
                {
                    if (kind == 0)
                        throw new System.NotSupportedException();
                    return kind;
                }
            }
            """);

        var error = Assert.Single(compilation.GetDiagnostics(TestContext.Current.CancellationToken), d => d.Severity == DiagnosticSeverity.Error);
        Assert.StartsWith("'System.NotSupportedException' might be thrown and is not declared", error.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void AnExtendedClosedTypeIsNamedInTheError()
    {
        var compilation = Compile("Extended", """
            public closed record Shape
            {
                public sealed record Circle(int Radius) : Shape;
            }

            public sealed record Square(int Side) : Shape;
            """);

        var error = Assert.Single(compilation.GetDiagnostics(TestContext.Current.CancellationToken), d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("'Shape' is closed and can only be extended by its nested types", error.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
    }

    private const string Net10Union = """
        #nullable enable
        public sealed record NotReady(int MissingDays);
        public sealed record Reading(decimal Value);
        public union Rsi(NotReady, Reading);

        public static class Indicator
        {
            public static Rsi At(int days)
                requires 0 <= days
                ensures days >= 15 ==> result is Reading
                => days < 15 ? new NotReady(15 - days) : new Reading(50m);

            public static bool Forgot(Rsi r)
                => r switch
                {
                    Reading => true,
                };
        }
        """;

    /// <summary>
    /// The types that .NET 10 does not have, which a project declares itself: the prelude has no copy of them. The constructor of
    /// <c>Attribute</c> has no contract, so that the attribute is not verified.
    /// </summary>
    private const string Net10UnionTypes = """
        #nullable enable
        namespace System.Runtime.CompilerServices
        {
            [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
            [Probatum.Contracts.NotVerified]
            public sealed class UnionAttribute : Attribute;

            public interface IUnion
            {
                object? Value { get; }
            }
        }
        """;

    private static CSharpCompilation CompileForNet10(params string[] sources)
        => AcceptanceSuite.CreateCompilation(
            "Net10", [.. sources.Select((s, i) => ($"Net10.{i}.cs", SourceText.From(s, System.Text.Encoding.UTF8)))], [], [])
            .WithReferences([.. Basic.Reference.Assemblies.Net100.References.All, MetadataReference.CreateFromFile(typeof(Probatum.Contracts.NotVerifiedAttribute).Assembly.Location)]);

    /// <summary>On .NET 10, a project that declares the types of the unions verifies its unions as on .NET 11.</summary>
    [Fact]
    public void UnionsVerifyOnNet10WithTheirDeclarations()
        => Assert.Equal(["14: MatchNotExhaustive"], GetErrors(CompileForNet10(Net10Union, Net10UnionTypes)));

    /// <summary>Without them, C# itself refuses the union: the prelude does not supply them.</summary>
    [Fact]
    public void UnionsOnNet10NeedTheirDeclarations()
    {
        var errors = GetErrors(CompileForNet10(Net10Union));
        Assert.Contains(errors, e => e.StartsWith("4: CS0518 ", StringComparison.Ordinal));
    }
}
