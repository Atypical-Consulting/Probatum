// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Xunit;

namespace Verifier.Acceptance;

/// <summary>
/// The intermediate program and the solver query of ten members. A difference is not always an error, but it must be read: set
/// <c>PROBATUM_UPDATE_SNAPSHOTS</c> to accept the new texts, then review them with <c>git diff</c>.
/// </summary>
public sealed class SnapshotTests
{
    private static readonly Lazy<string> s_folder = new(() =>
    {
        var folder = Directory.CreateTempSubdirectory("probatum-").FullName;
        var suite = new AcceptanceSuite(new("contractsDumpIvl", folder), new("contractsDumpSmt", folder));
        foreach (var file in AcceptanceSuite.FileNames)
            suite.Run(file);

        return folder;
    });

    public static TheoryData<string> Members =>
    [
        "RequiresEnsures.Abs-int-",       // a contract without state
        "Counter.Swap-int----int--int-",  // arrays and 'old'
        "Loops.IndexOf-int----int-",      // a loop
        "Termination.SumTo-int-",         // a recursive function and its fuel
        "Comprehensions.Min-int---",      // a comprehension
        "Frames.Preserve-Cell--Cell-",    // a frame
        "BoundedStack.Push-int-",         // a class invariant
        "Account.Withdraw-int-",          // an exception
        "Trees.Size-Tree-",               // a datatype
        "ForEach.Sum-int---",             // an iteration
    ];

    [Theory, MemberData(nameof(Members))]
    public void ProgramAndQueryDoNotChange(string member)
    {
        foreach (var extension in (ImmutableArray<string>)[".ivl", ".smt2"])
        {
            var name = member + extension;
            var actual = File.ReadAllText(Path.Combine(s_folder.Value, name)).ReplaceLineEndings("\n");
            if (Environment.GetEnvironmentVariable("PROBATUM_UPDATE_SNAPSHOTS") is not (null or ""))
                File.WriteAllText(Path.Combine(GetSourceFolder(), name), actual);
            else
                Assert.Equal(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Snapshots", name)).ReplaceLineEndings("\n"), actual);
        }
    }

    private static string GetSourceFolder([CallerFilePath] string path = "") => Path.Combine(Path.GetDirectoryName(path)!, "Snapshots");
}
