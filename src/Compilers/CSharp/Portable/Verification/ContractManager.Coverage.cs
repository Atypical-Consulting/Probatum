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
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Roslyn.Utilities;
using Verifier.Smt;

namespace Microsoft.CodeAnalysis.CSharp.FormalVerification
{
    // The values of the code that no contract describes. A second run of the solver finds them: it never decides of a proof.
    internal sealed partial class ContractManager
    {
        /// <summary>The folder that receives a file for each member.</summary>
        private const string CoverageFeature = "contractsCoverage";

        /// <param name="isProved">The verification of the member has succeeded.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ReportCoverage(MethodSymbol method, BoundBlock? body, ImmutableArray<BoundInitializer> initializers, bool isProved, BindingDiagnosticBag diagnostics, CancellationToken cancellationToken)
        {
            if (_compilation.Feature(CoverageFeature) is not { Length: > 0 } || body is null || method.IsImplicitlyDeclared)
                return;

            if (IsGhost(method))
            {
                if (!GetAssumptions(body).IsEmpty)
                    WriteCoverage(method, body, "ghost", []);

                return;
            }

            var subject = method.AssociatedSymbol ?? method;
            var location = method.GetFirstLocationOrNone();
            var values = ImmutableArray<(SyntaxNode Syntax, bool IsUsed)>.Empty;
            var state = "notProved";
            if (isProved)
            {
                var verifier = MemberVerifier.Translate(this, method, body, initializers, isTracking: true);
                if (!verifier.HasPostcondition)
                {
                    state = "noContract";
                }
                else if (GetUsedValues(verifier, cancellationToken) is { } used)
                {
                    state = "analyzed";

                    // The copies of an expression are on different paths: one that is used is enough.
                    values = verifier.TrackedValues.GroupBy(v => (v.Value.SyntaxTree, v.Value.Span))
                        .Select(g => (g.First().Value, g.Any(v => used.Contains(v.Key))))
                        .OrderBy(v => v.Item1.SyntaxTree.FilePath, StringComparer.Ordinal).ThenBy(v => v.Item1.SpanStart).ThenByDescending(v => v.Item1.Span.Length)
                        .ToImmutableArray();
                    foreach (var (syntax, isUsed) in values)
                    {
                        // One message for a value and its components.
                        if (!isUsed && !values.Any(v => !v.IsUsed && v.Syntax != syntax && v.Syntax.SyntaxTree == syntax.SyntaxTree && v.Syntax.Span.Contains(syntax.Span)))
                            diagnostics.Add(VerificationDiagnostic.NotCoveredByContract, syntax.Location, subject, GetSummary(syntax));
                    }
                }
                else
                {
                    state = "unknown";

                    // Nothing is known, which must not look like a complete contract.
                    var descriptor = VerificationDiagnostic.NotCoveredByContract.GetDescriptor();
                    diagnostics.DiagnosticBag?.Add(Diagnostic.Create(
                        new DiagnosticDescriptor(descriptor.Id, descriptor.Title, "The solver could not find what the contracts of '{0}' depend on", descriptor.Category, descriptor.DefaultSeverity, isEnabledByDefault: true),
                        location, subject));
                }
            }

            WriteCoverage(method, body, state, values);
        }

        /// <summary>What a proof relies on without a verification: the members that are not verified, and the facts that the ghost code assumes.</summary>
        private void ReportTrusted(MethodSymbol method, BoundBlock? body)
        {
            if (_compilation.Feature(CoverageFeature) is { Length: > 0 } && body is not null && !method.IsImplicitlyDeclared)
                WriteCoverage(method, body, "notVerified", []);
        }

        /// <summary>The contracts of the code of others, that nothing proves here.</summary>
        private void ReportTrusted(ContractsForDeclarationSyntax declaration)
        {
            if (_compilation.Feature(CoverageFeature) is not { Length: > 0 })
                return;

            // A type can have several blocks.
            var name = declaration.Type.ToString();
            var location = declaration.Type.GetLocation();
            WriteCoverage(name, $"{location.GetLineSpan().Path}({declaration.SpanStart})", name, location, "contractsFor", isPure: false, [], []);
        }

        private void WriteCoverage(MethodSymbol method, BoundBlock body, string state, ImmutableArray<(SyntaxNode Syntax, bool IsUsed)> values)
        {
            var name = method.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
            WriteCoverage(
                name, method.GetDocumentationCommentId() ?? name, (method.AssociatedSymbol ?? method).ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                method.GetFirstLocationOrNone(), state, IsPure(method), values, GetAssumptions(body));
        }

        private static ImmutableArray<SyntaxNode> GetAssumptions(BoundBlock body)
            => body.Syntax.DescendantNodes().OfType<AssumeStatementSyntax>().ToImmutableArray<SyntaxNode>();

        /// <param name="key">What makes the file different from the ones of the members that have the same letters, like the operators + and -.</param>
        private void WriteCoverage(
            string name, string key, string subject, Location location, string state, bool isPure, ImmutableArray<(SyntaxNode Syntax, bool IsUsed)> values, ImmutableArray<SyntaxNode> assumptions)
            => Dump(
                CoverageFeature, $"{name.Substring(0, Math.Min(name.Length, 100))}.{Hash.GetFNVHashCode(key):x8}", ".json",
                () => PrintCoverage(subject, location, state, isPure, values, assumptions));

        /// <summary>The variables that the proofs of the contracts use, or null when the solver does not find a proof again.</summary>
        private HashSet<string>? GetUsedValues(MemberVerifier verifier, CancellationToken cancellationToken)
        {
            if (verifier.Errors.Count > 0)
                return null;

            ImmutableArray<ProofResult> results;
            try
            {
                // The verification has already proved the checks of the code.
                var script = new SmtScript(verifier.Program, SmtSolver.DefaultResourceLimit, explained: id => IsContract(verifier.Obligations[id].Diagnostic) || IsStep(verifier.Obligations[id].Diagnostic));
                results = SmtSolver.Run(GetSolverPath(), script, cancellationToken);
            }
            catch (SmtException)
            {
                return null;
            }

            if (results.Any(r => r.Outcome != Outcome.Proved))
                return null;

            var proofs = results.ToLookup(r => r.Id);
            var values = new HashSet<string>();
            var visited = new HashSet<int>();
            var pending = new Stack<int>(results.Select(r => r.Id).Where(id => IsContract(verifier.Obligations[id].Diagnostic)));
            while (pending.Count > 0)
            {
                int id = pending.Pop();
                if (!visited.Add(id))
                    continue;

                foreach (var fact in proofs[id].SelectMany(r => r.Used))
                {
                    if (fact.Source is { } source)
                        values.Add(source);

                    // The invariants and the assertions of the user are steps of the proof. The checks of the code, like an overflow, are not:
                    // any other value that passes them would do.
                    foreach (int step in fact.Obligations.Where(o => IsStep(verifier.Obligations[o].Diagnostic)))
                        pending.Push(step);
                }
            }

            return values;
        }

        private static bool IsContract(VerificationDiagnostic diagnostic)
            => diagnostic is VerificationDiagnostic.PostconditionMightNotHold or VerificationDiagnostic.ExceptionalPostconditionMightNotHold
                or VerificationDiagnostic.InheritedPostconditionMightNotHold or VerificationDiagnostic.InvariantMightNotHoldOnExit;

        private static bool IsStep(VerificationDiagnostic diagnostic)
            => diagnostic is VerificationDiagnostic.AssertionMightNotHold or VerificationDiagnostic.CalcStepMightNotHold
                or VerificationDiagnostic.InvariantMightNotHoldOnEntry or VerificationDiagnostic.InvariantMightNotBeMaintained;

        private static string GetSummary(SyntaxNode syntax)
        {
            const int MaxLength = 60;
            var text = string.Join(" ", syntax.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return text.Length <= MaxLength ? text : text.Substring(0, MaxLength) + "...";
        }

        private static string PrintCoverage(
            string subject, Location location, string state, bool isPure, ImmutableArray<(SyntaxNode Syntax, bool IsUsed)> values, ImmutableArray<SyntaxNode> assumptions)
        {
            var output = new StringWriter();
            using (var writer = new JsonWriter(output))
            {
                writer.WriteObjectStart();
                writer.Write("member", subject);
                writer.Write("state", state);
                writer.Write("isPure", isPure);
                WriteLocation(location.GetLineSpan());
                writer.WriteArrayStart("values");
                foreach (var (syntax, isUsed) in values)
                {
                    writer.WriteObjectStart();
                    writer.Write("isUsed", isUsed);
                    WriteLocation(syntax.Location.GetLineSpan());
                    writer.WriteObjectEnd();
                }

                writer.WriteArrayEnd();
                writer.WriteArrayStart("assumptions");
                foreach (var assumption in assumptions)
                {
                    writer.WriteObjectStart();
                    WriteLocation(assumption.GetLocation().GetLineSpan());
                    writer.WriteObjectEnd();
                }

                writer.WriteArrayEnd();
                writer.WriteObjectEnd();

                // The lines and the columns start at 1, as in the messages of the compiler.
                void WriteLocation(FileLinePositionSpan span)
                {
                    writer.Write("path", span.Path);
                    writer.Write("line", span.StartLinePosition.Line + 1);
                    writer.Write("column", span.StartLinePosition.Character + 1);
                    writer.Write("endLine", span.EndLinePosition.Line + 1);
                    writer.Write("endColumn", span.EndLinePosition.Character + 1);
                }
            }

            return output.ToString();
        }
    }
}
