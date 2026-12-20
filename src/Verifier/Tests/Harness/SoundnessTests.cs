// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using Xunit;

namespace Verifier.Acceptance;

/// <summary>
/// Programs that try to prove something false, in addition to the acceptance suite. They use the same markers.
/// </summary>
public sealed class SoundnessTests
{
    public static string Folder { get; } = Path.Combine(AppContext.BaseDirectory, "Soundness");

    public static ImmutableArray<string> Files { get; } = [.. Directory.EnumerateFiles(Folder, "*.cs").Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];

    private static readonly Lazy<AcceptanceSuite> s_suite = new(() => new AcceptanceSuite(Folder, Files, []));

    public static TheoryData<string> FileNames => [.. Files];

    [Theory, MemberData(nameof(FileNames))]
    public void MatchesMarkers(string fileName)
    {
        var result = s_suite.Value.Run(fileName);
        Assert.True(result.Passed, result.Describe());
    }
}
