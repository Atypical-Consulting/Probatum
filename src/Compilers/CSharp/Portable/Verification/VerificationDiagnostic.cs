// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis.PooledObjects;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    /// <summary>
    /// The diagnostics of the verifier. The value is the number of the identifier (<c>FV0001</c>) and the name is the one
    /// of the catalogue in <c>docs/contracts/SPEC.md</c>. Both are stable: never reuse or renumber a value.
    /// Syntax errors are reported with <see cref="ErrorCode.ERR_ContractSyntaxError"/> instead.
    /// </summary>
    internal enum VerificationDiagnostic
    {
        PreconditionMightNotHold = 1,
        PostconditionMightNotHold = 2,
        ExceptionalPostconditionMightNotHold = 3,
        InheritedPostconditionMightNotHold = 4,
        OverridePreconditionTooStrong = 5,
        AssertionMightNotHold = 6,
        CalcStepMightNotHold = 7,
        InvariantMightNotHoldOnEntry = 8,
        InvariantMightNotBeMaintained = 9,
        CollectionModifiedDuringIteration = 10,
        InvariantMightNotHoldOnExit = 11,
        InvariantMightNotHoldAtCall = 12,
        OwnedObjectEscapes = 13,
        TerminationMightFail = 14,
        DecreasesStarNotAllowed = 15,
        ModifiesViolation = 16,
        ReadsViolation = 17,
        ImpureCallInContract = 18,
        WriteInPureMethod = 19,
        LambdaNotPure = 20,
        WriteInGhostContext = 21,
        GhostInCompiledCode = 22,
        QuantifierNotCompilable = 23,
        IndexOutOfRange = 24,
        KeyNotInMap = 25,
        EmptyRangeInMinMax = 26,
        DivisionByZero = 27,
        OverflowPossible = 28,
        NullDereference = 29,
        NullForgivingUnproven = 30,
        NonNullFieldNotInitialized = 31,
        NonNullArrayNotInitialized = 32,
        SubsetConstraintViolation = 33,
        SubsetTypeMayBeEmpty = 34,
        MatchNotExhaustive = 35,
        ClosedTypeExtended = 36,
        UndeclaredException = 37,
        MissingContract = 38,
        ContractVisibilityViolation = 39,
        ContractTargetNotFound = 40,
        VerificationResourceExceeded = 41,
        OldNotAllowedHere = 42,
        UnknownLabel = 43,
        ResultInVoidMethod = 44,
        ResultIsAmbiguous = 45,
        AssumeStatement = 46,
        NoTriggerFound = 47,
        ContractKeywordShadowed = 48,
        NotSupportedInVerifiedCode = 49,
        SolverNotAvailable = 50,
        NotCoveredByContract = 51,
    }

    internal static class VerificationDiagnosticFacts
    {
        private static readonly ImmutableDictionary<VerificationDiagnostic, DiagnosticDescriptor> s_descriptors = CreateDescriptors();

        internal static DiagnosticDescriptor GetDescriptor(this VerificationDiagnostic diagnostic) => s_descriptors[diagnostic];

        internal static void Add(this BindingDiagnosticBag diagnostics, VerificationDiagnostic diagnostic, Location location, params object[] arguments)
            => diagnostics.DiagnosticBag?.Add(Diagnostic.Create(diagnostic.GetDescriptor(), location, arguments));

        private static ImmutableDictionary<VerificationDiagnostic, DiagnosticDescriptor> CreateDescriptors()
        {
            var builder = ImmutableDictionary.CreateBuilder<VerificationDiagnostic, DiagnosticDescriptor>();
            add(VerificationDiagnostic.PreconditionMightNotHold, "The precondition of '{0}' might not hold here");
            add(VerificationDiagnostic.PostconditionMightNotHold, "This postcondition might not hold when '{0}' returns");
            add(VerificationDiagnostic.ExceptionalPostconditionMightNotHold, "This postcondition might not hold when '{0}' throws");
            add(VerificationDiagnostic.InheritedPostconditionMightNotHold, "A postcondition inherited from '{0}' might not hold");
            add(VerificationDiagnostic.OverridePreconditionTooStrong, "This precondition is not implied by the precondition of '{0}'");
            add(VerificationDiagnostic.AssertionMightNotHold, "This assertion might not hold");
            add(VerificationDiagnostic.CalcStepMightNotHold, "This calculation step might not hold");
            add(VerificationDiagnostic.InvariantMightNotHoldOnEntry, "This loop invariant might not hold on entry");
            add(VerificationDiagnostic.InvariantMightNotBeMaintained, "This loop invariant might not be maintained by the loop body");
            add(VerificationDiagnostic.CollectionModifiedDuringIteration, "The collection might be modified during its iteration");
            add(VerificationDiagnostic.InvariantMightNotHoldOnExit, "The invariant of '{0}' might not hold on exit");
            add(VerificationDiagnostic.InvariantMightNotHoldAtCall, "The invariant of '{0}' might not hold at this call");
            add(VerificationDiagnostic.OwnedObjectEscapes, "The owned object '{0}' escapes from its owner");
            add(VerificationDiagnostic.TerminationMightFail, "Termination cannot be proven: {0}");
            add(VerificationDiagnostic.DecreasesStarNotAllowed, "'decreases *' is only allowed in an impure method that is itself declared 'decreases *'");
            add(VerificationDiagnostic.ModifiesViolation, "This write might be outside of the 'modifies' clause");
            add(VerificationDiagnostic.ReadsViolation, "This read might be outside of the 'reads' clause");
            add(VerificationDiagnostic.ImpureCallInContract, "'{0}' is not pure and cannot be used in a specification");
            add(VerificationDiagnostic.WriteInPureMethod, "A pure method cannot write to the heap");
            add(VerificationDiagnostic.LambdaNotPure, "This lambda might not be pure and total: {0}");
            add(VerificationDiagnostic.WriteInGhostContext, "Ghost code cannot write to the compiled state");
            add(VerificationDiagnostic.GhostInCompiledCode, "'{0}' is ghost and cannot be used in compiled code");
            add(VerificationDiagnostic.QuantifierNotCompilable, "An unbounded quantifier cannot be used in compiled code");
            add(VerificationDiagnostic.IndexOutOfRange, "The index might be out of range");
            add(VerificationDiagnostic.KeyNotInMap, "The key might not be in the map");
            add(VerificationDiagnostic.EmptyRangeInMinMax, "The range of '{0}' might be empty");
            add(VerificationDiagnostic.DivisionByZero, "The divisor might be zero");
            add(VerificationDiagnostic.OverflowPossible, "The result might not fit in '{0}'");
            add(VerificationDiagnostic.NullDereference, "This dereference might be a null dereference");
            add(VerificationDiagnostic.NullForgivingUnproven, "This expression might be null");
            add(VerificationDiagnostic.NonNullFieldNotInitialized, "The non-nullable field '{0}' might be null when the constructor returns");
            add(VerificationDiagnostic.NonNullArrayNotInitialized, "The elements of this non-nullable array are null");
            add(VerificationDiagnostic.SubsetConstraintViolation, "The value might not satisfy the constraint of '{0}'");
            add(VerificationDiagnostic.SubsetTypeMayBeEmpty, "No witness was found for '{0}'");
            add(VerificationDiagnostic.MatchNotExhaustive, "The switch might not cover every case");
            add(VerificationDiagnostic.ClosedTypeExtended, "'{0}' is closed and can only be extended by its nested types");
            add(VerificationDiagnostic.UndeclaredException, "'{0}' might be thrown and is not declared");
            add(VerificationDiagnostic.MissingContract, "'{0}' has no contract");
            add(VerificationDiagnostic.ContractVisibilityViolation, "'{0}' is less visible than '{1}', whose contract mentions it");
            add(VerificationDiagnostic.ContractTargetNotFound, "'{0}' does not exist in '{1}'");
            add(VerificationDiagnostic.VerificationResourceExceeded, "The proof of '{0}' exceeded the resource limit of the solver");
            add(VerificationDiagnostic.OldNotAllowedHere, "'old' is only allowed in a context with two states");
            add(VerificationDiagnostic.UnknownLabel, "There is no label '{0}' in scope");
            add(VerificationDiagnostic.ResultInVoidMethod, "'result' cannot be used in a method that returns no value");
            add(VerificationDiagnostic.ResultIsAmbiguous, "'result' is ambiguous: a parameter has the same name");
            add(VerificationDiagnostic.AssumeStatement, "This fact is assumed without proof", DiagnosticSeverity.Warning);
            add(VerificationDiagnostic.NoTriggerFound, "No trigger was found for this quantifier: its proof may be slow or unstable", DiagnosticSeverity.Warning);
            add(VerificationDiagnostic.ContractKeywordShadowed, "'{0}' refers to an existing member, not to the contract statement", DiagnosticSeverity.Warning);
            add(VerificationDiagnostic.NotSupportedInVerifiedCode, "{0} is not supported in verified code");
            add(VerificationDiagnostic.SolverNotAvailable, "The solver cannot be started: {0}");
            add(VerificationDiagnostic.NotCoveredByContract, "No contract of '{0}' depends on '{1}'", DiagnosticSeverity.Warning);
            return builder.ToImmutable();

            void add(VerificationDiagnostic diagnostic, string messageFormat, DiagnosticSeverity severity = DiagnosticSeverity.Error)
                => builder.Add(diagnostic, new DiagnosticDescriptor(
                    id: "FV" + ((int)diagnostic).ToString("0000", CultureInfo.InvariantCulture),
                    title: diagnostic.ToString(),
                    messageFormat,
                    category: "Verification",
                    severity,
                    isEnabledByDefault: true,
                    // An error that could be suppressed would be a proof accepted without being true.
                    customTags: severity == DiagnosticSeverity.Error ? [WellKnownDiagnosticTags.NotConfigurable] : []));
        }
    }
}
