// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Verifier.Ivl;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    // The declarations that are not members: the subset types and the class invariants.
    internal sealed partial class MemberVerifier
    {
        private MemberVerifier(ContractManager contracts, string name, SyntaxNode syntax)
        {
            _contracts = contracts;
            _method = null!;
            _contract = null!;
            _group = [];
            _logic = new Logic(contracts, name);
            _declarations = [syntax];
            CurrentScope = new Scope { Heap = s_heap, OldHeap = s_heap };
            _isGhost = true;
        }

        /// <summary>The constraint must have a meaning for every value of the base type, and a value must satisfy it.</summary>
        internal static MemberVerifier Translate(ContractManager contracts, SubsetType type)
        {
            var verifier = new MemberVerifier(contracts, type.Name, type.Syntax);
            verifier.Translate(() =>
            {
                verifier.StartProcedure(type.Name);
                verifier.Assume(Logic.IsGood(s_heap));
                var value = new Variable(type.Value.Name, verifier._logic.GetSort(type.BaseType.Type, type.Syntax.BaseType));
                var facts = verifier._logic.GetFacts(value, type.BaseType, s_heap);
                var parent = contracts.GetSubsetType(type.Syntax.BaseType);
                verifier.InBranch(() =>
                {
                    verifier.Assume(facts);
                    if (parent is not null)
                        verifier.Assume(verifier._logic.GetSubsetCondition(parent, value));

                    verifier.CheckWellFormed(type.Condition, verifier.CurrentScope.With(type.Value, value), verifier.CurrentContext);
                });

                // One of these values is enough: a type that contains none of them needs an explicit witness.
                var condition = Expr.And(facts, verifier._logic.GetSubsetCondition(type, value));
                var witnesses = verifier.GetWitnesses(type, condition).Select(w => condition.Substitute(v => v.Equals(value) ? w : null));
                verifier.Check(Expr.Or(witnesses), VerificationDiagnostic.SubsetTypeMayBeEmpty, type.Syntax.Identifier.GetLocation(), verifier.CurrentContext, related: null, type.Name);
            });
            return verifier;
        }

        /// <summary>The default value, and the numbers of the constraint with their neighbors.</summary>
        private IEnumerable<Expr> GetWitnesses(SubsetType type, Expr condition)
        {
            yield return _logic.GetDefaultValue(type.BaseType.Type, type.Syntax.BaseType);
            if (type.BaseType.Type.SpecialType == SpecialType.System_String)
            {
                yield return _logic.GetString("");
                yield return _logic.GetString("a");
            }

            if (_logic.GetSort(type.BaseType.Type) == Sort.Int)
            {
                var numbers = condition.DescendantsAndSelf().OfType<Literal>().Where(l => l.Sort == Sort.Int)
                    .Select(l => BigInteger.Parse(l.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)).Append(BigInteger.Zero);
                foreach (var number in numbers.SelectMany(n => new[] { n, n + 1, n - 1, -n }).Distinct())
                    yield return Expr.Int(number);
            }

            if (_logic.GetSort(type.BaseType.Type) == Sort.Real)
            {
                // The bounds of the type are in the condition too, and have no neighbor.
                var numbers = condition.DescendantsAndSelf().OfType<Literal>().Where(l => l.Sort == Sort.Real)
                    .Select(l => decimal.Parse(l.Text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture))
                    .Where(n => n > decimal.MinValue && n < decimal.MaxValue).Append(0m).ToImmutableArray();
                foreach (var number in numbers.SelectMany(n => new[] { n, n + 1, n - 1, -n }).Distinct())
                    yield return _logic.GetDecimal(number);
            }

            if (Logic.IsFloating(type.BaseType.Type))
            {
                var numbers = condition.DescendantsAndSelf().OfType<Application>().Where(a => a.Function == "float.of_real<Floating>").Select(a => a.Arguments[1]).OfType<Literal>()
                    .Select(l => double.Parse(l.Text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)).ToImmutableArray();
                foreach (var number in numbers.SelectMany(n => new[] { n, n + 1, n - 1, -n, n / 2 }).Distinct())
                    yield return _logic.GetFloating(type.BaseType.Type.SpecialType == SpecialType.System_Single ? (float)number : number, type.BaseType.Type);
            }
        }

        /// <summary>The conditions must have a meaning for every object of the class, and only depend on what it owns.</summary>
        internal static MemberVerifier Translate(ContractManager contracts, ClassInvariant invariant)
        {
            var type = invariant.Type;
            var verifier = new MemberVerifier(contracts, type.ToDisplayString(), type.GetNonNullSyntaxNode());
            verifier.Translate(() =>
            {
                verifier.StartProcedure("invariant of " + type.Name);
                verifier.Assume(Logic.IsGood(s_heap));
                verifier.Assume(verifier._logic.GetFacts(s_this, TypeWithAnnotations.Create(type, NullableAnnotation.NotAnnotated), s_heap));
                verifier.CurrentScope = verifier.CurrentScope with { This = s_this };
                verifier._isPure = true;
                verifier._ownReads = [verifier._logic.GetFrameItem(s_heap, s_this, type)];
                if (contracts.GetInvariantType(type.BaseTypeNoUseSiteDiagnostics) is { } parent)
                    verifier.Assume(verifier._logic.HasInvariant(s_heap, s_this, parent));

                foreach (var condition in invariant.Conditions)
                    verifier.AssumeWellFormed(condition, verifier.CurrentScope);
            });
            return verifier;
        }

        /// <summary>An object that the member owns must not be reachable from outside.</summary>
        /// <param name="container">The object that receives the reference, or null when it is returned.</param>
        private void CheckOwned(BoundExpression node, Expr value, Expr? container)
        {
            value = Logic.GetObject(value);
            if (value.Sort != Logic.Ref || CurrentScope.This is not { } instance || IsKnownNew(node) || !OwnsObjects(_method.ContainingType))
                return;

            if (container is null && _method.DeclaredAccessibility == Accessibility.Private || instance.Equals(container))
                return;

            var items = ImmutableArray.Create(_logic.GetFrameItem(s_heap, instance, _method.ContainingType));
            Check(
                Expr.Or(Expr.Equal(value, Logic.Null), Expr.Equal(value, instance), Expr.Not(Logic.IsIn(value, items)), container is null ? Expr.False : Logic.IsIn(container, items)),
                VerificationDiagnostic.OwnedObjectEscapes, node, CurrentContext, RemoveConversions(node).Syntax.ToString());
        }

        private static bool IsKnownNew(BoundExpression node) => RemoveConversions(node) is BoundObjectCreationExpression or BoundArrayCreation or BoundLiteral or BoundThisReference;

        private bool OwnsObjects(NamedTypeSymbol type)
        {
            for (var current = _contracts.GetInvariantType(type); current is not null; current = _contracts.GetInvariantType(current.BaseTypeNoUseSiteDiagnostics))
            {
                if (!_contracts.GetInvariant(current).OwnedFields.IsEmpty)
                    return true;
            }

            return false;
        }
    }
}
