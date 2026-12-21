// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Generic;
using System.Linq;
using Verifier.Ivl;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    // The names of the values of the code, to know which ones the proofs of the contracts use.
    internal sealed partial class MemberVerifier
    {
        private bool _isTracking;
        private readonly Dictionary<string, SyntaxNode> _trackedValues = [];

        /// <summary>
        /// The variables that stand for a value of the code: what is assigned, what is returned, and the components of the datatypes and
        /// of the tuples. An expression that is translated several times has one variable for each time.
        /// </summary>
        internal IReadOnlyDictionary<string, SyntaxNode> TrackedValues => _trackedValues;

        internal bool HasPostcondition => !_contract.Ensures.IsEmpty || _contract.Throws.Any(t => t.Content.Condition is not null);

        private Scope WithTracking(Scope scope) => _isTracking && !_isGhost ? scope with { Track = Track } : scope;

        private Expr Track(BoundExpression node, Expr value)
        {
            // The body of a lambda has a value for each argument: its bound variables mean nothing here.
            if (!_isTracking || _isGhost || value.FreeVariables().Any(v => v.Name.Contains('?')))
                return value;

            var variable = new Variable($"{Verifier.Ivl.Assign.SourcePrefix}{++_lastTemporary}", value.Sort);
            _trackedValues.Add(variable.Name, node.Syntax);
            Emit(new Assign(variable, value));
            return variable;
        }
    }
}
