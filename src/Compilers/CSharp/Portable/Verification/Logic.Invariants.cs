// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Verifier.Ivl;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    // A class C with an invariant has a predicate and a set of objects: what its users would write as Valid() and Repr.
    internal sealed partial class Logic
    {
        private static readonly Sort s_objects = new("Set", Ref);

        private readonly HashSet<string> _invariants = [];
        private readonly Queue<NamedTypeSymbol> _pendingInvariants = new();

        private void RequireInvariant(NamedTypeSymbol type)
        {
            if (!_invariants.Add(GetInvariantName(type)))
                return;

            Declare(GetInvariantName(type), [Fuel, Heap, Ref], Sort.Bool);
            Declare(GetRepresentationName(type), [Fuel, Heap, Ref], s_objects);
            _pendingInvariants.Enqueue(type);
        }

        private static string GetInvariantName(NamedTypeSymbol type) => $"invariant[{GetTypeName(type)}]";

        private static string GetRepresentationName(NamedTypeSymbol type) => $"owned[{GetTypeName(type)}]";

        /// <summary>The object satisfies the invariant of its static type, and of the base classes of this type.</summary>
        internal Expr HasInvariant(Expr heap, Expr reference, NamedTypeSymbol type, Expr? fuel = null)
        {
            RequireInvariant(type);
            return Expr.Apply(GetInvariantName(type), Sort.Bool, fuel ?? CreateFuel(2), heap, reference);
        }

        /// <summary>The object, and the ones that it owns directly or not.</summary>
        private Expr GetRepresentation(Expr heap, Expr reference, NamedTypeSymbol type, Expr? fuel = null)
        {
            RequireInvariant(type);
            return Expr.Apply(GetRepresentationName(type), s_objects, fuel ?? CreateFuel(2), heap, reference);
        }

        /// <summary>In a frame, an object stands for everything that it owns.</summary>
        internal Expr GetFrameItem(Expr heap, Expr value, TypeSymbol? type)
            => value.Sort == Ref && _contracts.GetInvariantType(type) is { } owner ? GetRepresentation(heap, value, owner) : value;

        /// <summary>The invariants that a call requires: the one of the receiver, and the ones of the arguments.</summary>
        internal IEnumerable<Expr> GetRequiredInvariants(MethodSymbol method, Expr heap, Expr? instance, ImmutableArray<Expr> arguments)
        {
            if (method.MethodKind != MethodKind.Constructor && instance is not null && ContractManager.HasImplicitInvariant(method) && _contracts.GetInvariantType(method.ContainingType) is { } type)
                yield return HasInvariant(heap, instance, type);

            foreach (var parameter in method.Parameters)
            {
                if (parameter.RefKind != RefKind.Out && _contracts.GetInvariantType(parameter.Type) is { } parameterType)
                    yield return Expr.Or(Expr.Equal(arguments[parameter.Ordinal], Null), HasInvariant(heap, arguments[parameter.Ordinal], parameterType));
            }
        }

        /// <summary>
        /// The invariants that a call ensures. The objects that the receiver owns at the end are the ones that it owned before, or
        /// new ones: the callers would know nothing of their own objects otherwise.
        /// </summary>
        internal IEnumerable<Expr> GetEnsuredInvariants(MethodSymbol method, Expr heap, Expr oldHeap, Expr? instance, ImmutableArray<Expr> arguments, Expr? result)
        {
            // An iterator only writes its own objects: it does not break an invariant, and other code runs before the iteration ends.
            if (_contracts.IsIteratorMethod(method))
                yield break;

            if (instance is not null && _contracts.GetInvariantType(method.ContainingType) is { } type)
            {
                var reference = CreateBoundVariable("r", Ref);
                var isOwned = Contains(GetRepresentation(heap, instance, type), reference);
                var isNew = Expr.Not(IsAllocated(oldHeap, reference));
                // True by definition. The solver would only see the set inside of a quantifier otherwise, and would not use its axioms.
                if (method.MethodKind == MethodKind.Constructor || ContractManager.HasImplicitInvariant(method))
                    yield return Contains(GetRepresentation(heap, instance, type), instance);

                if (method.MethodKind == MethodKind.Constructor)
                {
                    yield return HasInvariant(heap, instance, type);
                    yield return Expr.ForAll([reference], Expr.Implies(isOwned, isNew), [isOwned]);
                }
                else if (ContractManager.HasImplicitInvariant(method))
                {
                    yield return HasInvariant(heap, instance, type);
                    if (!_contracts.IsPure(method))
                        yield return Expr.ForAll([reference], Expr.Implies(isOwned, Expr.Or(Contains(GetRepresentation(oldHeap, instance, type), reference), isNew)), [isOwned]);
                }
            }

            foreach (var parameter in method.Parameters)
            {
                if (_contracts.GetInvariantType(parameter.Type) is { } parameterType)
                    yield return Expr.Or(Expr.Equal(arguments[parameter.Ordinal], Null), HasInvariant(heap, arguments[parameter.Ordinal], parameterType));
            }

            if (result is not null && _contracts.GetInvariantType(_contracts.GetResultType(method).Type) is { } resultType)
                yield return Expr.Or(Expr.Equal(result, Null), HasInvariant(heap, result, resultType));
        }

        private void AddInvariantAxioms(NamedTypeSymbol type)
        {
            var declaration = _contracts.GetInvariant(type);
            var scope = new Scope { Heap = s_heap, OldHeap = s_heap, This = s_reference, TypeMap = type.TypeSubstitution };
            var parent = _contracts.GetInvariantType(type.BaseTypeNoUseSiteDiagnostics);
            var deeper = Expr.Apply("fuel.succ", Fuel, s_fuel);

            // The depth of the unfolding does not change the value.
            var invariant = HasInvariant(s_heap, s_reference, type, s_fuel);
            var definition = HasInvariant(s_heap, s_reference, type, deeper);
            var representation = GetRepresentation(s_heap, s_reference, type, s_fuel);
            var content = GetRepresentation(s_heap, s_reference, type, deeper);
            Program.Axioms.Add(Expr.ForAll([s_fuel, s_heap, s_reference], Expr.Equal(definition, invariant), [definition]));
            Program.Axioms.Add(Expr.ForAll([s_fuel, s_heap, s_reference], Expr.Equal(content, representation), [content]));

            // The object, the objects of the owned fields, and what they own.
            var item = CreateBoundVariable("x", Ref);
            var parts = new List<Expr> { Expr.Equal(item, s_reference) };
            var conditions = new List<Expr>();
            if (parent is not null)
            {
                parts.Add(Contains(GetRepresentation(s_heap, s_reference, parent, s_fuel), item));
                conditions.Add(HasInvariant(s_heap, s_reference, parent, s_fuel));
            }

            foreach (var definitionField in declaration.OwnedFields)
            {
                var field = definitionField.AsMember(type);
                var value = ReadField(s_heap, s_reference, field, field.Type);
                if (value.Sort != Ref)
                    throw new UnsupportedConstructException(field.GetNonNullSyntaxNode(), "an owned field that does not contain an object");

                var isNotNull = Expr.Not(Expr.Equal(value, Null));
                parts.Add(Expr.And(isNotNull, Expr.Equal(item, value)));
                if (_contracts.GetInvariantType(field.Type) is { } fieldType)
                {
                    parts.Add(Expr.And(isNotNull, Contains(GetRepresentation(s_heap, value, fieldType, s_fuel), item)));
                    conditions.Add(Expr.Implies(isNotNull, HasInvariant(s_heap, value, fieldType, s_fuel)));
                }
            }

            // What a reference hides can only add objects and conditions.
            var isOwned = Contains(representation, item);
            Program.Axioms.Add(Expr.ForAll(
                [s_fuel, s_heap, s_reference, item],
                declaration.IsHidden ? Expr.Implies(Expr.Or(parts), Contains(content, item)) : Expr.Equal(Contains(content, item), Expr.Or(parts)), [Contains(content, item)]));

            // The conditions, in the states where the fields have values of their types.
            conditions.AddRange(declaration.Conditions.Select(c => Translate(c, scope)));
            Program.Axioms.Add(Expr.ForAll(
                [s_fuel, s_heap, s_reference],
                Expr.Implies(Expr.And(IsGood(s_heap), IsAllocated(s_heap, s_reference), IsInstance(s_reference, type)), declaration.IsHidden ? Expr.Implies(definition, Expr.And(conditions)) : Expr.Equal(definition, Expr.And(conditions))),
                [definition]));

            // Both only depend on the owned objects.
            var other = new Variable("h'", Heap);
            var field1 = CreateBoundVariable("f", Field);
            var left = ReadBox(s_heap, item, field1);
            var right = ReadBox(other, item, field1);
            var unchanged = Expr.ForAll([item, field1], Expr.Implies(isOwned, Expr.Equal(left, right)), [left], [right]);
            var isGood = Expr.And(IsGood(s_heap), IsGood(other), IsAllocated(s_heap, s_reference), IsAllocated(other, s_reference), unchanged);
            foreach (var value in new[] { invariant, representation })
            {
                var otherValue = value.Substitute(v => v.Equals(s_heap) ? other : null);
                Program.Axioms.Add(Expr.ForAll([s_fuel, s_heap, s_reference, other], Expr.Implies(isGood, Expr.Equal(value, otherValue)), [value, otherValue]));
            }
        }
    }
}
