// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Roslyn.Utilities;
using Verifier.Ivl;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    /// <summary>The code uses a construct that the verifier does not know. Nothing is said about the member.</summary>
    internal sealed class UnsupportedConstructException(SyntaxNode? syntax, string description) : Exception(description)
    {
        public SyntaxNode? Syntax { get; } = syntax;
    }

    /// <summary>
    /// Maps the types and the members of C# to the sorts and the functions of the logic, for the proof of one member. The
    /// axioms about a symbol are added the first time that it is used, so that the solver only sees what matters.
    /// </summary>
    internal sealed partial class Logic
    {
        internal static readonly Sort Ref = new("Ref");
        internal static readonly Sort Heap = new("Heap");
        internal static readonly Sort Field = new("Field");
        internal static readonly Sort Val = new("Val");
        internal static readonly Sort Str = new("Str");
        internal static readonly Sort Fuel = new("Fuel");

        internal static readonly Expr Null = Expr.Apply("null", Ref);
        internal static readonly Expr NullString = Expr.Apply("string.null", Str);

        private static readonly Variable s_heap = new("h", Heap);
        private static readonly Variable s_reference = new("r", Ref);
        private static readonly Variable s_index = new("i", Sort.Int);

        private readonly ContractManager _contracts;
        /// <remarks>A type of the program can have the name of a sort.</remarks>
        private readonly Dictionary<string, object> _names = new[] { Sort.Bool, Sort.Int, Sort.Real, Floating, Ref, Str, Field, Heap, new Sort("Val"), new Sort("Closure"), new Sort("Fuel") }.ToDictionary(s => s.Name, s => (object)s, StringComparer.Ordinal);
        private int _lastBoundVariable;

        internal IvlProgram Program { get; }

        internal Logic(ContractManager contracts, string name)
        {
            _contracts = contracts;
            Program = new IvlProgram { Name = name };
        }

        /// <summary>A variable for a quantifier. Its name is unique, so that the substitutions cannot capture it.</summary>
        internal Variable CreateBoundVariable(string name, Sort sort) => new($"{name}?{++_lastBoundVariable}", sort);

        /// <summary>The names are readable, and a suffix separates the symbols that have the same one.</summary>
        private string GetName(string name, object identity)
        {
            for (int i = 0; ; i++)
            {
                var candidate = i == 0 ? name : $"{name}#{i}";
                if (!_names.TryGetValue(candidate, out var existing))
                {
                    _names.Add(candidate, identity);
                    return candidate;
                }

                if (existing.Equals(identity))
                    return candidate;
            }
        }

        private static string GetTypeName(TypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

        #region Sorts

        private readonly Dictionary<TypeSymbol, Sort> _datatypes = new(Symbols.SymbolEqualityComparer.IgnoringNullable);

        internal Sort GetSort(TypeSymbol type, SyntaxNode? syntax = null)
        {
            switch (type.EnumUnderlyingTypeOrSelf().OriginalDefinition.SpecialType)
            {
                case SpecialType.System_Boolean:
                    return Sort.Bool;

                case SpecialType.System_String:
                    return Str;

                case var integral when GetRange(integral) is not null:
                    return Sort.Int;

                case SpecialType.System_Decimal:
                    return Sort.Real;

                case SpecialType.System_Double or SpecialType.System_Single:
                    return Floating;

                case SpecialType.System_Nullable_T:
                    return GetNullable(type).Sort;
            }

            switch (type)
            {
                case TypeParameterSymbol parameter:
                    return new Sort(GetName("T." + parameter.Name, parameter));

                case NamedTypeSymbol { IsTupleType: true }:
                    return GetTuple(type).Sort;

                case NamedTypeSymbol when IsSpan(type):
                    GetSort(GetSpanElementType(type).Type, syntax);
                    return DeclareSpan();

                case NamedTypeSymbol named when ContractManager.GetGhostCollection(named) is not GhostCollectionKind.None and var kind:
                    var arguments = named.TypeArgumentsWithAnnotationsNoUseSiteDiagnostics.SelectAsArray(t => GetSort(t.Type, syntax));
                    return new Sort(kind switch { GhostCollectionKind.Sequence => "Seq", GhostCollectionKind.Set => "Set", GhostCollectionKind.Multiset => "Multiset", _ => "Map" }, arguments);

                case NamedTypeSymbol named when named.Equals(_contracts.IntegerType):
                    return Sort.Int;

                case NamedTypeSymbol named when _contracts.GetDatatype(named) is { } datatype:
                    return GetDatatypeSort(datatype);

                case NamedTypeSymbol when IsUnion(type):
                    return GetUnion(type, syntax).Sort;

                case { TypeKind: TypeKind.Class or TypeKind.Interface or TypeKind.Delegate }:
                case ArrayTypeSymbol { IsSZArray: true }:
                    return Ref;

                default:
                    throw new UnsupportedConstructException(syntax, $"the type '{GetTypeName(type)}'");
            }
        }

        internal static bool IsReference(TypeSymbol type)
            => type.TypeKind is TypeKind.Class or TypeKind.Interface or TypeKind.Delegate or TypeKind.Array or TypeKind.Dynamic;

        /// <summary>The values of a machine integer, or null for another type.</summary>
        internal static (BigInteger Low, BigInteger High)? GetRange(SpecialType type) => type switch
        {
            SpecialType.System_SByte => (sbyte.MinValue, sbyte.MaxValue),
            SpecialType.System_Byte => (byte.MinValue, byte.MaxValue),
            SpecialType.System_Int16 => (short.MinValue, short.MaxValue),
            SpecialType.System_UInt16 => (ushort.MinValue, ushort.MaxValue),
            SpecialType.System_Int32 => (int.MinValue, int.MaxValue),
            SpecialType.System_UInt32 => (uint.MinValue, uint.MaxValue),
            SpecialType.System_Int64 => (long.MinValue, long.MaxValue),
            SpecialType.System_UInt64 => (ulong.MinValue, ulong.MaxValue),
            SpecialType.System_Char => (char.MinValue, char.MaxValue),
            _ => null,
        };

        internal static (BigInteger Low, BigInteger High)? GetRange(TypeSymbol type) => GetRange(type.EnumUnderlyingTypeOrSelf().SpecialType);

        internal static Expr InRange(Expr value, (BigInteger Low, BigInteger High) range)
            => Expr.And(Expr.Int(range.Low) <= value, value <= Expr.Int(range.High));

        /// <summary>The real number is a value of the type <c>decimal</c>.</summary>
        internal static Expr IsDecimal(Expr value) => Expr.And(IsInDecimalRange(value), Expr.Equal(Round(value), value));

        internal static Expr IsInDecimalRange(Expr value) => Expr.And(Expr.Real(decimal.MinValue) <= value, value <= Expr.Real(decimal.MaxValue));

        /// <summary>The value that an operator of <c>decimal</c> gives when <paramref name="exact"/> is its mathematical result.</summary>
        internal static Expr Round(Expr exact) => Expr.Apply("decimal.round<Real>", Sort.Real, exact);

        #region Floating point

        /// <summary>The values of <c>double</c> and of <c>float</c>.</summary>
        internal static readonly Sort Floating = new("Floating");

        internal static bool IsFloating(TypeSymbol type) => type.SpecialType is SpecialType.System_Double or SpecialType.System_Single;

        private static Expr GetFormat(TypeSymbol type) => Expr.Int(type.SpecialType == SpecialType.System_Single ? 32 : 64);

        private static Expr GetKind(Expr value) => Expr.Apply("float.kind<Floating>", Sort.Int, value);

        private static Expr GetNumber(Expr value) => Expr.Apply("float.value<Floating>", Sort.Real, value);

        internal static Expr IsFinite(Expr value) => Expr.Equal(GetKind(value), Expr.Int(0));

        /// <summary>The value has the precision and the limits of its type.</summary>
        private static Expr IsRounded(Expr value, TypeSymbol type)
        {
            var (number, max) = (GetNumber(value), Expr.Apply("float.max<Floating>", Sort.Real, GetFormat(type)));
            return Expr.Implies(IsFinite(value), Expr.And(Expr.Equal(Expr.Apply("float.round<Floating>", Sort.Real, GetFormat(type), number), number), Expr.Real(0m) - max <= number, number <= max));
        }

        /// <summary>The integer part, toward zero.</summary>
        internal static Expr TruncateFloating(Expr value) => Expr.Apply("float.truncate<Floating>", Sort.Int, value);

        /// <summary>The operator of the machine, or null for another one. It is the same in a contract.</summary>
        internal static Expr? GetFloatingResult(BinaryOperatorKind kind, Expr left, Expr right, TypeSymbol type)
        {
            var name = kind.Operator() switch
            {
                BinaryOperatorKind.Addition => "add",
                BinaryOperatorKind.Subtraction => "subtract",
                BinaryOperatorKind.Multiplication => "multiply",
                BinaryOperatorKind.Division => "divide",
                _ => null,
            };
            return name is null ? null : Expr.Apply($"float.{name}<Floating>", Floating, GetFormat(type), left, right);
        }

        private static Expr IsLess(Expr left, Expr right) => Expr.Apply("float.less<Floating>", Sort.Bool, left, right);

        /// <summary>The operator <c>==</c>: NaN is different from itself.</summary>
        internal static Expr AreEqualNumbers(Expr left, Expr right) => Expr.Apply("float.equal<Floating>", Sort.Bool, left, right);

        private readonly HashSet<Expr> _floatings = [];

        internal Expr GetFloating(double value, TypeSymbol type)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return Expr.Apply("float.of_kind<Floating>", Floating, Expr.Int(double.IsNaN(value) ? 2 : value > 0 ? 1 : -1));

            var number = Expr.Real(value);
            var result = Expr.Apply("float.of_real<Floating>", Floating, GetFormat(type), number);
            if (_floatings.Add(result))
                Program.Axioms.Add(Expr.And(IsFinite(result), Expr.Equal(GetNumber(result), number), Expr.Equal(Expr.Apply("float.round<Floating>", Sort.Real, GetFormat(type), number), number)));

            return result;
        }

        #endregion

        private readonly HashSet<string> _decimals = [];

        internal Expr GetDecimal(decimal value)
        {
            var literal = Expr.Real(value);
            if (_decimals.Add(literal.ToString()))
                Program.Axioms.Add(Expr.Equal(Round(literal), literal));

            return literal;
        }

        /// <summary>The name of a sort inside of the name of a datatype, whose brackets would be read as templates.</summary>
        private static string Mangle(Sort sort) => sort.ToString().Replace('<', '{').Replace('>', '}').Replace(',', ';');

        /// <summary>A tuple is a datatype with one constructor.</summary>
        internal (Sort Sort, string Constructor, ImmutableArray<Variable> Items) GetTuple(TypeSymbol type)
        {
            var sorts = ((NamedTypeSymbol)type).TupleElementTypesWithAnnotations.SelectAsArray(t => GetSort(t.Type));
            var name = $"Tuple[{string.Join(";", sorts.Select(Mangle))}]";
            var sort = new Sort(name);
            var items = sorts.SelectAsArray((s, i) => new Variable($"{name}.Item{i + 1}", s));
            DeclareDatatype(type, sort, [new Constructor(name + ".new", items)]);
            return (sort, name + ".new", items);
        }

        /// <summary><c>T?</c> for a value type: nothing, or a value.</summary>
        internal (Sort Sort, Expr None, string Some, Variable Value) GetNullable(TypeSymbol type)
        {
            var underlying = GetSort(type.GetNullableUnderlyingType());
            var name = $"Nullable[{Mangle(underlying)}]";
            var sort = new Sort(name);
            var value = new Variable(name + ".Value", underlying);
            DeclareDatatype(type, sort, [new Constructor(name + ".null", []), new Constructor(name + ".new", [value])]);
            return (sort, Expr.Apply(name + ".null", sort), name + ".new", value);
        }

        private void DeclareDatatype(TypeSymbol type, Sort sort, ImmutableArray<Constructor> constructors)
        {
            // Two types can have the same sort: (int, int) and (long, long).
            if (_datatypes.TryAdd(type, sort) && !Program.Datatypes.Any(d => d.Sort == sort))
                Program.Datatypes.Add(new Datatype(sort, constructors));
        }

        /// <summary>The value of a field that nothing has assigned.</summary>
        internal Expr GetDefaultValue(TypeSymbol type, SyntaxNode? syntax = null)
        {
            var sort = GetSort(type, syntax);
            return sort == Sort.Int ? Expr.Int(0)
                : sort == Sort.Bool ? Expr.False
                : sort == Sort.Real ? Expr.Real(0m)
                : sort == Floating ? GetFloating(0, type)
                : sort == Ref ? Null
                : sort == Str ? NullString
                : sort == Span ? CreateSpan(Null, Expr.Int(0), Expr.Int(0))
                : sort.Name switch
                {
                    "Seq" => Expr.Apply($"seq.empty<{sort.Arguments[0]}>", sort),
                    "Set" => Expr.Apply($"set.empty<{sort.Arguments[0]}>", sort),
                    "Multiset" => Expr.Apply($"multiset.empty<{sort.Arguments[0]}>", sort),
                    "Map" => Expr.Apply($"map.empty<{sort.Arguments[0]},{sort.Arguments[1]}>", sort),
                    _ => type.IsNullableType() ? GetNullable(type).None
                        : type.IsTupleType ? Expr.Apply(GetTuple(type).Constructor, sort, ((NamedTypeSymbol)type).TupleElementTypesWithAnnotations.SelectAsArray(t => GetDefaultValue(t.Type, syntax)))
                        : _contracts.GetDatatype(type) is { } datatype ? GetNullOfDatatype(datatype)
                        : IsUnion(type) ? GetEmptyUnion(type, syntax)
                        : Expr.Apply($"default[{sort}]", Declare($"default[{sort}]", [], sort)),
                };
        }

        /// <summary>The value that stands for null in a sort, or null when the type has no such value.</summary>
        internal Expr? GetNull(TypeSymbol type)
            => IsReference(type) || type.SpecialType == SpecialType.System_String || type.IsNullableType() || IsUnion(type) ? GetDefaultValue(type) : null;

        /// <summary>
        /// The value that a non-nullable location of the type excludes, or null when the type has no such value. It is the null of the
        /// sort, except for a type parameter.
        /// </summary>
        internal Expr? GetExcluded(TypeSymbol type)
            => type is TypeParameterSymbol parameter ? GetExcludedValue(parameter) : GetNull(type);

        /// <summary>
        /// The value that the type argument excludes from a type parameter: null for a non-nullable reference, the empty value of a
        /// union, and a value outside the type for the others. The caller assumes the facts of the type argument, so a value given as a
        /// <c>T</c> is proved not to be it, and a parameter of type <c>T</c> is not it. Nothing relates it to <c>default(T)</c>, which is
        /// null for <c>string</c> and not for <c>int</c>. It only serves these facts: a test such as <c>x is null</c> is about the value
        /// that the code sees, null for a <c>string?</c> argument, which is not excluded.
        /// </summary>
        private Expr GetExcludedValue(TypeParameterSymbol parameter)
        {
            var sort = GetSort(parameter);
            var name = $"null[{sort}]";
            return Expr.Apply(name, Declare(name, [], sort));
        }

        private Sort Declare(string name, ImmutableArray<Sort> parameters, Sort result)
        {
            if (_names.TryAdd(name, name))
                Program.Functions.Add(new Function(name, parameters, result));

            return result;
        }

        #endregion

        #region Datatypes

        private const int MaxInstantiations = 32;

        private Sort GetDatatypeSort(NamedTypeSymbol datatype)
        {
            if (_datatypes.TryGetValue(datatype, out var sort))
                return sort;

            // The components of a generic datatype can be bigger instantiations of it, without end.
            if (_datatypes.Keys.Count(t => t.OriginalDefinition.Equals(datatype.OriginalDefinition)) > MaxInstantiations)
                throw new UnsupportedConstructException(syntax: null, $"a datatype that contains ever bigger instantiations of itself ('{datatype.OriginalDefinition.ToDisplayString()}')");

            // The sort is registered first: the components can have the same type.
            var name = GetName(GetTypeName(datatype).Replace('<', '{').Replace('>', '}'), datatype);
            sort = new Sort(name);
            _datatypes.Add(datatype, sort);
            int position = Program.Datatypes.Count;
            var constructors = ContractManager.GetConstructors(datatype).SelectAsArray(
                c => new Constructor(GetConstructorName(sort, c), _contracts.GetComponents(c).SelectAsArray(p => new Variable(GetComponentName(sort, p), GetSort(p.Type)))));

            Program.Datatypes.Insert(position, new Datatype(sort, constructors.Insert(0, new Constructor(name + ".null", []))));

            // The size of a value: it is built from its components, so that they are smaller. This is what makes a recursion
            // on the components terminate.
            var value = new Variable("d", sort);
            var rank = GetRank(value)!;
            Program.Axioms.Add(Expr.ForAll([value], Expr.Int(0) <= rank, [rank]));
            foreach (var constructor in ContractManager.GetConstructors(datatype))
            {
                // A value is valid when its components are.
                var components = _contracts.GetComponents(constructor);
                var variables = components.SelectAsArray(c => CreateBoundVariable(c.Name, GetSort(c.Type)));
                var created = Expr.Apply(GetConstructorName(sort, constructor), sort, variables.SelectAsArray(v => (Expr)v));
                var areValid = Expr.And(components.Zip(variables, (c, v) => GetFacts(v, c.TypeWithAnnotations, heap: null)));
                Program.Axioms.Add(variables.IsEmpty ? IsValid(created) : Expr.ForAll(variables, Expr.Implies(areValid, IsValid(created)), [created]));

                foreach (var component in components)
                {
                    var part = Expr.Apply(GetComponentName(sort, component), GetSort(component.Type), value);
                    var facts = GetFacts(part, component.TypeWithAnnotations, heap: null);
                    if (_contracts.IsDatatype(component.Type))
                        facts = Expr.And(facts, GetRank(part)! < rank);

                    Program.Axioms.Add(Expr.ForAll([value], Expr.Implies(Expr.And(IsValid(value), IsConstructor(value, constructor)), facts), [part]));
                }
            }

            return sort;
        }

        private static string GetConstructorName(Sort sort, NamedTypeSymbol constructor)
            // The declaration of a constructor outside of its datatype has an error. It is not a value of the datatype.
            => ContractManager.GetConstructors(constructor.OriginalDefinition.BaseTypeNoUseSiteDiagnostics.OriginalDefinition).Contains(constructor.OriginalDefinition)
                ? $"{sort}.{constructor.Name}"
                : throw new UnsupportedConstructException(null, $"the type '{constructor.Name}', which is not nested in its closed base type,");

        private static string GetComponentName(Sort sort, PropertySymbol component) => $"{sort}.{component.ContainingType.Name}.{component.Name}";

        private Expr GetNullOfDatatype(NamedTypeSymbol datatype)
        {
            var sort = GetDatatypeSort(datatype);
            return Expr.Apply(sort + ".null", sort);
        }

        internal Expr Construct(NamedTypeSymbol constructor, ImmutableArray<Expr> components)
        {
            var sort = GetDatatypeSort(_contracts.GetDatatype(constructor)!);
            return Expr.Apply(GetConstructorName(sort, constructor), sort, components);
        }

        internal Expr IsConstructor(Expr value, NamedTypeSymbol constructor)
            => Expr.Apply("is-" + GetConstructorName(value.Sort, constructor), Sort.Bool, value);

        internal Expr GetComponent(Expr value, PropertySymbol component)
            => Expr.Apply(GetComponentName(value.Sort, component), GetSort(component.Type), value);

        /// <summary>The components have the values that their types allow. Every value that a program builds satisfies it.</summary>
        private Expr IsValid(Expr value)
        {
            var name = $"valid[{value.Sort}]";
            return Expr.Apply(name, Declare(name, [value.Sort], Sort.Bool), value);
        }

        /// <summary>The size of a value of a datatype, or null for another sort.</summary>
        internal Expr? GetRank(Expr value)
        {
            if (!_datatypes.ContainsValue(value.Sort) || value.Sort.Name.StartsWith("Tuple[", StringComparison.Ordinal) || value.Sort.Name.StartsWith("Nullable[", StringComparison.Ordinal))
                return null;

            var name = $"rank[{value.Sort}]";
            return Expr.Apply(name, Declare(name, [value.Sort], Sort.Int), value);
        }

        #endregion

        #region Types

        private readonly List<(NamedTypeSymbol? Class, int Id)> _types = [];
        private readonly Dictionary<string, int> _typeIds = [];

        internal static Expr TypeOf(Expr reference) => Expr.Apply("type.of", Sort.Int, reference);

        /// <summary>The exact type of the object is <paramref name="type"/>.</summary>
        internal Expr HasExactType(Expr reference, TypeSymbol type) => Expr.Equal(TypeOf(reference), Expr.Int(GetTypeId(type)));

        /// <summary>The object is not null, and its type is <paramref name="type"/> or derives from it.</summary>
        internal Expr IsInstance(Expr reference, TypeSymbol type)
            => Expr.And(Expr.Not(Expr.Equal(reference, Null)), HasType(reference, type));

        private Expr HasType(Expr reference, TypeSymbol type)
            => type.SpecialType == SpecialType.System_Object ? Expr.True
                : type is NamedTypeSymbol { IsSealed: false } ? IsSubtype(TypeOf(reference), type)
                : HasExactType(reference, type);

        private Expr IsSubtype(Expr type, TypeSymbol parent)
        {
            var name = $"subtype[{GetTypeId(parent)}:{GetTypeName(parent)}]";
            return Expr.Apply(name, Declare(name, [Sort.Int], Sort.Bool), type);
        }

        private int GetTypeId(TypeSymbol type)
        {
            // string[] and string?[] do not have the same elements.
            var key = type.ToDisplayString(SymbolDisplayFormat.TestFormat.AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier));
            if (_typeIds.TryGetValue(key, out int id))
                return id;

            id = _typeIds.Count + 1;
            _typeIds.Add(key, id);
            var named = type as NamedTypeSymbol;
            foreach (var (other, otherId) in _types)
            {
                if (named is not null && other is not null)
                {
                    AddTypeAxioms(named, id, other, otherId);
                    AddTypeAxioms(other, otherId, named, id);
                }
            }

            _types.Add((named, id));
            if (named is { IsSealed: false })
                Program.Axioms.Add(IsSubtype(Expr.Int(id), named));

            return id;
        }

        private void AddTypeAxioms(NamedTypeSymbol type, int id, NamedTypeSymbol parent, int parentId)
        {
            var discarded = CompoundUseSiteInfo<AssemblySymbol>.Discarded;
            bool derives = type.IsDerivedFrom(parent, TypeCompareKind.AllIgnoreOptions, ref discarded)
                || parent.IsInterface && type.AllInterfacesWithDefinitionUseSiteDiagnostics(ref discarded).Contains(parent, Symbols.SymbolEqualityComparer.AllIgnoreOptions);
            var variable = new Variable("t", Sort.Int);

            if (derives && !parent.IsSealed)
            {
                Program.Axioms.Add(type.IsSealed
                    ? IsSubtype(Expr.Int(id), parent)
                    : Expr.ForAll([variable], Expr.Implies(IsSubtype(variable, type), IsSubtype(variable, parent)), [IsSubtype(variable, type)]));
                return;
            }

            // With type parameters, the two types can be the same one.
            if (parent.IsSealed || type.ContainsTypeParameter() || parent.ContainsTypeParameter())
                return;

            // An object whose exact type is this one does not belong to the other type.
            Program.Axioms.Add(Expr.Not(IsSubtype(Expr.Int(id), parent)));

            // A class has one base class: no object belongs to two classes that do not derive from each other.
            if (type is { IsSealed: false, TypeKind: TypeKind.Class } && parent.TypeKind == TypeKind.Class && id < parentId
                && !parent.IsDerivedFrom(type, TypeCompareKind.AllIgnoreOptions, ref discarded))
            {
                Program.Axioms.Add(Expr.ForAll(
                    [variable], Expr.Not(Expr.And(IsSubtype(variable, type), IsSubtype(variable, parent))), [IsSubtype(variable, type), IsSubtype(variable, parent)]));
            }
        }

        /// <summary>
        /// What is known of a value because of its type: the range of an integer, the type of an object, and that it is allocated.
        /// </summary>
        /// <param name="heap">The heap in which the value exists, or null when the value cannot contain a mutable object.</param>
        /// <param name="isGhost">The arithmetic of the ghost code is not bounded, so that nothing is said about an integer.</param>
        internal Expr GetFacts(Expr value, TypeWithAnnotations type, Expr? heap, bool isGhost = false, bool isNullChecked = true)
        {
            var symbol = type.Type;
            if (GetRange(symbol) is { } range)
                return isGhost ? Expr.True : InRange(value, range);

            if (symbol.SpecialType == SpecialType.System_Decimal)
                return isGhost ? Expr.True : IsDecimal(value);

            if (IsFloating(symbol))
                return IsRounded(value, symbol);

            if (symbol.SpecialType == SpecialType.System_String)
                return isNullChecked && IsNonNullable(type) ? Expr.Not(Expr.Equal(value, NullString)) : Expr.True;

            if (symbol is TypeParameterSymbol parameter)
                return isNullChecked && IsNonNullable(type) ? Expr.Not(Expr.Equal(value, GetExcludedValue(parameter))) : Expr.True;

            if (_contracts.GetDatatype(symbol) is { } datatype)
            {
                var isNotNull = Expr.Not(Expr.Equal(value, GetNullOfDatatype(datatype)));
                return Expr.And(
                    IsValid(value),
                    symbol.Equals(datatype, TypeCompareKind.AllIgnoreOptions) ? Expr.True : Expr.Implies(isNotNull, IsConstructor(value, (NamedTypeSymbol)symbol)),
                    isNullChecked && IsNonNullable(type) ? isNotNull : Expr.True);
            }

            if (IsUnion(symbol))
                return GetUnionFacts(value, type, heap, isGhost, isNullChecked);

            if (value.Sort == Ref)
            {
                var isNull = Expr.Equal(value, Null);
                return Expr.And(
                    heap is null ? Expr.True : IsAllocated(heap, value),
                    isNullChecked && IsNonNullable(type) ? Expr.Not(isNull) : Expr.True,
                    Expr.Implies(Expr.Not(isNull), symbol.TypeKind == TypeKind.Delegate ? Expr.True : HasType(value, symbol)));
            }

            if (value.Sort == Span)
            {
                var array = SpanArray(value);
                return Expr.And(
                    GetFacts(array, TypeWithAnnotations.Create(GetSpanArrayType(symbol), NullableAnnotation.Annotated), heap),
                    Expr.Int(0) <= SpanStart(value),
                    Expr.Int(0) <= SpanLength(value),
                    SpanStart(value) + SpanLength(value) <= ArrayLength(array),
                    Expr.Implies(Expr.Equal(array, Null), Expr.Equal(value, GetDefaultValue(symbol))));
            }

            if (symbol.IsTupleType)
            {
                var items = GetTuple(symbol).Items;
                return Expr.And(((NamedTypeSymbol)symbol).TupleElementTypesWithAnnotations.Select(
                    (t, i) => GetFacts(Expr.Apply(items[i].Name, items[i].Sort, value), t, heap, isGhost, isNullChecked)));
            }

            if (symbol.IsNullableType())
            {
                var (_, none, _, content) = GetNullable(symbol);
                return Expr.Implies(
                    Expr.Not(Expr.Equal(value, none)),
                    GetFacts(Expr.Apply(content.Name, content.Sort, value), symbol.GetNullableUnderlyingTypeWithAnnotations(), heap, isGhost, isNullChecked));
            }

            // The objects of a ghost collection exist, like every object that the code can name.
            if (heap is not null && value.Sort.Arguments is [var element] && element == Ref)
            {
                if (value.Sort.Name == "Set")
                {
                    var item = CreateBoundVariable("x", Ref);
                    var contains = Contains(value, item);
                    return Expr.ForAll([item], Expr.Implies(contains, IsAllocated(heap, item)), [contains]);
                }

                if (value.Sort.Name == "Seq")
                {
                    var index = CreateBoundVariable("i", Sort.Int);
                    var item = Expr.Apply("seq.at<Ref>", Ref, value, index);
                    return Expr.ForAll([index], Expr.Implies(Expr.And(Expr.Int(0) <= index, index < SequenceLength(value)), IsAllocated(heap, item)), [item]);
                }
            }

            return Expr.True;
        }

        /// <summary>The part of <see cref="GetFacts"/> that a value of the ghost code may not satisfy, because its numbers are not bounded.</summary>
        internal Expr GetNumberFacts(Expr value, TypeSymbol type)
            => GetRange(type) is { } range ? InRange(value, range)
                : type.SpecialType == SpecialType.System_Decimal ? IsDecimal(value)
                : IsFloating(type) ? IsRounded(value, type)
                : type.IsTupleType ? Expr.And(GetTuple(type).Items.Zip(
                    ((NamedTypeSymbol)type).TupleElementTypesWithAnnotations, (i, t) => GetNumberFacts(Expr.Apply(i.Name, i.Sort, value), t.Type)))
                : type.IsNullableType() && GetNullable(type) is var (_, none, _, content)
                    ? Expr.Implies(Expr.Not(Expr.Equal(value, none)), GetNumberFacts(Expr.Apply(content.Name, content.Sort, value), type.GetNullableUnderlyingType()))
                : IsUnion(type) ? GetUnionNumberFacts(value, type)
                : Expr.True;

        /// <summary>
        /// The code that does not use the nullable reference types is verified as if it had no nullable reference. The type of a
        /// union excludes its empty value, like a reference type excludes null, and a type parameter excludes the value that its type
        /// argument excludes.
        /// </summary>
        internal static bool IsNonNullable(TypeWithAnnotations type)
            => (type.Type.IsReferenceType || IsUnion(type.Type) || type.Type is TypeParameterSymbol) && !type.NullableAnnotation.IsAnnotated();

        /// <summary>The default value of the type, the one of the elements of a new array, may be a value that the type excludes.</summary>
        internal static bool HasExcludedDefault(TypeWithAnnotations type)
            => IsNonNullable(type) || type.Type.IsTupleType && ((NamedTypeSymbol)type.Type).TupleElementTypesWithAnnotations.Any(HasExcludedDefault);

        #endregion

        #region Heap

        private readonly HashSet<string> _arrayTypes = [];
        private readonly Dictionary<FieldSymbol, Expr> _fields = new(ReferenceEqualityComparer.Instance);

        internal static Expr IsAllocated(Expr heap, Expr reference)
            => reference.Equals(Null) ? Expr.True : Expr.Apply("heap.allocated", Sort.Bool, heap, reference);

        internal static Expr IsGood(Expr heap) => Expr.Apply("heap.good", Sort.Bool, heap);

        internal static Expr Box(Expr value) => Expr.Apply($"box<{value.Sort}>", Val, value);

        internal static Expr Unbox(Expr value, Sort sort) => Expr.Apply($"unbox<{sort}>", sort, value);

        internal static Expr ReadBox(Expr heap, Expr reference, Expr field) => Expr.Apply("heap.read", Val, heap, reference, field);

        internal static Expr Write(Expr heap, Expr reference, Expr field, Expr value) => Expr.Apply("heap.write", Heap, heap, reference, field, Box(value));

        internal static Expr Element(Expr index) => Expr.Apply("element", Field, index);

        internal static Expr ArrayLength(Expr array) => Expr.Apply("array.length", Sort.Int, array);

        internal static Expr SequenceLength(Expr sequence) => Expr.Apply($"seq.length<{sequence.Sort.Arguments[0]}>", Sort.Int, sequence);

        internal static Expr SequenceAppend(Expr sequence, Expr item)
            => Expr.Apply($"seq.concat<{item.Sort}>", sequence.Sort, sequence, Expr.Apply($"seq.unit<{item.Sort}>", sequence.Sort, item));

        internal static Expr SequenceItem(Expr sequence, Expr index) => Expr.Apply($"seq.at<{sequence.Sort.Arguments[0]}>", sequence.Sort.Arguments[0], sequence, index);

        /// <summary>
        /// The operations are replaced by their definition: the sets that only appear inside of a quantifier would not be known by
        /// the solver, and no axiom about them would apply.
        /// </summary>
        internal static Expr Contains(Expr set, Expr item)
        {
            if (set is Application { Function: var function, Arguments: var arguments } && function.IndexOf('<') is > 0 and var end)
            {
                switch (function[..end])
                {
                    case "set.empty": return Expr.False;
                    case "set.add": return Expr.Or(Expr.Equal(item, arguments[1]), Contains(arguments[0], item));
                    case "set.union": return Expr.Or(Contains(arguments[0], item), Contains(arguments[1], item));
                    case "set.intersection": return Expr.And(Contains(arguments[0], item), Contains(arguments[1], item));
                    case "set.difference": return Expr.And(Contains(arguments[0], item), Expr.Not(Contains(arguments[1], item)));
                }
            }

            return Expr.Apply($"set.contains<{item.Sort}>", Sort.Bool, set, item);
        }

        internal static Expr ArrayElements(Expr heap, Expr array, Sort element) => Expr.Apply($"array.elements<{element}>", new Sort("Seq", element), heap, array);

        internal Expr ReadField(Expr heap, Expr reference, FieldSymbol field, TypeSymbol type, SyntaxNode? syntax = null)
            => Unbox(ReadBox(heap, reference, GetField(field, syntax)), GetSort(type, syntax));

        internal Expr ReadElement(Expr heap, Expr array, Expr index, ArrayTypeSymbol type, SyntaxNode? syntax = null)
        {
            var sort = GetSort(type.ElementType, syntax);
            if (_arrayTypes.Add(type.ToDisplayString(SymbolDisplayFormat.TestFormat.AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier))))
            {
                var element = Unbox(ReadBox(s_heap, s_reference, Element(s_index)), sort);
                var facts = GetFacts(element, type.ElementTypeWithAnnotations, s_heap);
                Program.Axioms.Add(Expr.ForAll([s_heap, s_reference, s_index], Expr.Implies(Expr.And(IsGood(s_heap), HasExactType(s_reference, type)), facts), [element]));
            }

            return Unbox(ReadBox(heap, array, Element(index)), sort);
        }

        /// <summary>The member being verified is a constructor.</summary>
        internal bool HasConstructing { get; set; }

        /// <summary>The object whose constructor is being verified. Its fields do not satisfy their types yet.</summary>
        internal Expr Constructing => Expr.Apply("constructing", Declare("constructing", [], Ref));

        /// <summary>The constant that stands for a field. The ones that only a constructor writes have a negative number.</summary>
        internal Expr GetField(FieldSymbol field, SyntaxNode? syntax = null)
        {
            field = field.OriginalDefinition;
            if (_fields.TryGetValue(field, out var constant))
                return constant;

            int number = _fields.Count + 1;
            var name = GetName($"{GetTypeName(field.ContainingType)}.{(field.AssociatedSymbol ?? field).Name}", field);
            constant = Expr.Apply(name, Field);
            _fields.Add(field, constant);
            Program.Functions.Add(new Function(name, [], Field));
            Program.Axioms.Add(Expr.Equal(constant, Expr.Apply("field", Field, Expr.Int(field.IsReadOnly && field is not ContractGhostFieldSymbol ? -number : number))));

            // The fields of a generic type have one sort for each instantiation: nothing is said about the ones that depend on
            // a type parameter, except a field of type T, which is not the value that the type argument excludes. Its sort is the one
            // of T, which only the members of the generic type read.
            if (!field.Type.ContainsTypeParameter() || field.Type is TypeParameterSymbol)
            {
                var value = Unbox(ReadBox(s_heap, s_reference, constant), GetSort(field.Type, syntax));
                var isGhost = _contracts.IsDeclaredGhost(field);
                var facts = GetFacts(value, field.TypeWithAnnotations, s_heap, isGhost, isNullChecked: false);
                if (!isGhost && IsInitialized(field))
                {
                    var initialized = IsNonNullable(field.TypeWithAnnotations) && GetExcluded(field.Type) is { } none ? Expr.Not(Expr.Equal(value, none)) : Expr.True;
                    if (GetSubsetType(field) is { } subset)
                        initialized = Expr.And(initialized, GetSubsetCondition(subset, value));

                    facts = Expr.And(facts, HasConstructing ? Expr.Implies(Expr.Not(Expr.Equal(s_reference, Constructing)), initialized) : initialized);
                }

                if (facts != Expr.True)
                    Program.Axioms.Add(Expr.ForAll([s_heap, s_reference], Expr.Implies(IsGood(s_heap), facts), [ReadBox(s_heap, s_reference, constant)]));
            }

            return constant;
        }

        internal SubsetType? GetSubsetType(FieldSymbol field) => _contracts.GetSubsetType(field.AssociatedSymbol ?? field);

        /// <summary>The verifier has checked that every constructor gives a value to the field.</summary>
        private bool IsInitialized(FieldSymbol field)
            => field.ContainingType.InstanceConstructors is [var constructor, ..] && !field.IsStatic && (_contracts.IsVerified(constructor) || _contracts.IsInitialized(field.ContainingType));

        #endregion

        #region Strings

        private readonly Dictionary<string, Expr> _strings = new(StringComparer.Ordinal);

        internal Expr GetString(string value)
        {
            if (_strings.TryGetValue(value, out var constant))
                return constant;

            var name = $"string#{_strings.Count}";
            constant = Expr.Apply(name, Declare(name, [], Str));
            Program.Axioms.Add(Expr.Equal(Expr.Apply("string.length", Sort.Int, constant), Expr.Int(value.Length)));
            for (int i = 0; i < value.Length; i++)
                Program.Axioms.Add(Expr.Equal(Expr.Apply("string.at", Sort.Int, constant, Expr.Int(i)), Expr.Int(value[i])));

            Program.Axioms.Add(Expr.Not(Expr.Equal(constant, NullString)));
            foreach (var other in _strings.Values)
                Program.Axioms.Add(Expr.Not(Expr.Equal(constant, other)));

            _strings.Add(value, constant);
            return constant;
        }

        #endregion
    }
}
