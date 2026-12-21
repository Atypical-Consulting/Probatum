// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Microsoft.CodeAnalysis.CSharp.Symbols;
using Verifier.Ivl;
using Verifier.Smt;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    // The proof of one member. The assemblies of the verifier are only loaded when these methods run.
    internal sealed partial class ContractManager
    {
        /// <summary>The path of the solver. The <c>PROBATUM_SOLVER</c> variable and the <c>PATH</c> are the other sources.</summary>
        private const string SolverPathFeature = "contractsSolverPath";
        private const string SolverPathVariable = "PROBATUM_SOLVER";

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Prove(MethodSymbol method, BoundBlock? body, ImmutableArray<BoundInitializer> initializers, BindingDiagnosticBag diagnostics, CancellationToken cancellationToken)
        {
            bool isProved = Prove(
                MemberVerifier.Translate(this, method, body, initializers), method.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat), method.AssociatedSymbol ?? method, method.GetFirstLocationOrNone(),
                diagnostics, cancellationToken);
            ReportCoverage(method, body, initializers, isProved, diagnostics, cancellationToken);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Prove(ClassInvariant invariant, BindingDiagnosticBag diagnostics, CancellationToken cancellationToken)
            => Prove(MemberVerifier.Translate(this, invariant), $"{invariant.Type}.invariant", invariant.Type, invariant.Type.GetFirstLocationOrNone(), diagnostics, cancellationToken);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Prove(SubsetType type, BindingDiagnosticBag diagnostics, CancellationToken cancellationToken)
            => Prove(MemberVerifier.Translate(this, type), $"{type.Namespace}.{type.Name}", type.Name, type.Syntax.Identifier.GetLocation(), diagnostics, cancellationToken);

        /// <param name="name">The name of the files that the options of the tests ask for.</param>
        /// <param name="subject">The declaration, as the messages name it.</param>
        /// <returns>Every obligation is proved.</returns>
        private bool Prove(MemberVerifier verifier, string name, object subject, Location location, BindingDiagnosticBag diagnostics, CancellationToken cancellationToken)
        {
            var reported = new HashSet<(VerificationDiagnostic, Location)>();
            foreach (var error in verifier.Errors)
                Report(error, []);

            foreach (var quantifier in verifier.QuantifiersWithoutTrigger)
                diagnostics.Add(VerificationDiagnostic.NoTriggerFound, quantifier.Location);

            if (verifier.Errors.Count > 0)
                return false;

            Dump("contractsDumpIvl", name, ".ivl", () => IvlPrinter.Print(verifier.Program));
            var script = new SmtScript(verifier.Program, SmtSolver.DefaultResourceLimit);
            Dump("contractsDumpSmt", name, ".smt2", script.ToString);
            ImmutableArray<ProofResult> results;
            try
            {
                results = SmtSolver.Run(GetSolverPath(), script, cancellationToken);
            }
            catch (SmtException e)
            {
                diagnostics.Add(VerificationDiagnostic.SolverNotAvailable, location, e.Message);
                return false;
            }

            foreach (var result in results)
            {
                // The frame of a call means nothing when its precondition does not hold.
                var obligation = verifier.Obligations[result.Id];
                if (result.Outcome == Outcome.Failed
                    && !(obligation.Diagnostic == VerificationDiagnostic.ModifiesViolation && (reported.Contains((VerificationDiagnostic.PreconditionMightNotHold, obligation.Location)) || reported.Contains((VerificationDiagnostic.InvariantMightNotHoldAtCall, obligation.Location)))))
                {
                    Report(obligation, result.Values);
                }
            }

            // One message is enough: the limit says nothing about the code.
            if (results.Any(r => r.Outcome == Outcome.ResourceLimit))
                diagnostics.Add(VerificationDiagnostic.VerificationResourceExceeded, location, subject);

            return results.All(r => r.Outcome == Outcome.Proved);

            void Report(ProofObligation obligation, ImmutableArray<(string Name, SExpr Value)> values)
            {
                if (!reported.Add((obligation.Diagnostic, obligation.Location)))
                    return;

                var descriptor = obligation.Diagnostic.GetDescriptor();
                IEnumerable<Location>? related = obligation.Related is null ? null : [obligation.Related];
                if (!values.IsEmpty)
                {
                    var example = string.Join(", ", values.Select(v => $"{v.Name} = {Print(v.Value)}"));
                    descriptor = new DiagnosticDescriptor(
                        descriptor.Id, descriptor.Title, $"{descriptor.MessageFormat} (possible counterexample: {example.Replace("{", "{{").Replace("}", "}}")})",
                        descriptor.Category, descriptor.DefaultSeverity, isEnabledByDefault: true, customTags: descriptor.CustomTags.ToArray());
                }

                diagnostics.DiagnosticBag?.Add(Diagnostic.Create(descriptor, obligation.Location, additionalLocations: related, messageArgs: obligation.Arguments.ToArray()));
            }
        }

        /// <summary>A number or a Boolean. The solver writes <c>-1</c> as <c>(- 1)</c>, and a third as <c>(/ 1.0 3.0)</c>.</summary>
        private static string Print(SExpr value)
            => value.Items is [{ Atom: "-" }, var operand] ? "-" + Print(operand)
                : value.Items is [{ Atom: "/" }, var dividend, var divisor] ? $"{Print(dividend)}/{Print(divisor)}"
                : value.ToString();

        private string GetSolverPath()
        {
            if (_compilation.Feature(SolverPathFeature) is { Length: > 0 } feature)
                return feature;

            return Environment.GetEnvironmentVariable(SolverPathVariable) is { Length: > 0 } variable ? variable : "z3";
        }

        /// <summary>Writes a step of the translation in a folder, for the tests and for the diagnosis of a proof.</summary>
        private void Dump(string feature, string name, string extension, Func<string> print)
        {
            if (_compilation.Feature(feature) is not { Length: > 0 } folder)
                return;

            // The compiler separates its features at the spaces: the package writes the ones of a path as "%20".
            folder = folder.Replace("%20", " ");
            var fileName = string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is '.' or '_' ? c : '-'));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, fileName + extension), print());
        }
    }
}
