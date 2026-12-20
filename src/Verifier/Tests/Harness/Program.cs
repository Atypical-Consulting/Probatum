// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Verifier.Acceptance;

// The test platforms start this executable with their own arguments. These options select the report mode instead:
//   --report               run all the cases and print a report per file and per milestone
//   --folder <folder>      use the cases of another folder
//   --only <prefix>        same, for the cases whose file name starts with the prefix
//   --dump-ivl <folder>    also write the intermediate program of each verified member
//   --dump-smt <folder>    also write the solver query of each verified member
string[] options = ["--report", "--folder", "--only", "--dump-ivl", "--dump-smt"];
if (!args.Any(options.Contains))
    return await Xunit.Runner.InProc.SystemConsole.ConsoleRunner.Run(args);

var features = new List<KeyValuePair<string, string>>();
var prefix = "";
var folder = AcceptanceSuite.CasesDirectory;
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--report":
            break;
        case "--folder" when i + 1 < args.Length:
            folder = Path.GetFullPath(args[++i]);
            break;
        case "--only" when i + 1 < args.Length:
            prefix = args[++i];
            break;
        case "--dump-ivl" or "--dump-smt" when i + 1 < args.Length:
            features.Add(new(args[i] == "--dump-ivl" ? "contractsDumpIvl" : "contractsDumpSmt", Path.GetFullPath(args[++i])));
            break;
        default:
            Console.Error.WriteLine($"Unknown or incomplete option: {args[i]}");
            return 2;
    }
}

string[] files = [.. Directory.EnumerateFiles(folder, "*.cs").Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];
var suite = new AcceptanceSuite(folder, files, features);
var results = files.Where(f => f.StartsWith(prefix, StringComparison.Ordinal)).Select(suite.Run).ToList();
foreach (var result in results)
    Console.Write(result.Describe());

Console.WriteLine();
foreach (var milestone in results.GroupBy(r => AcceptanceSuite.GetMilestone(r.FileName)).OrderBy(g => g.Key, StringComparer.Ordinal))
    Console.WriteLine($"{milestone.Key}: {milestone.Count(r => r.Passed)}/{milestone.Count()} cases pass");

return results.All(r => r.Passed != AcceptanceSuite.ExpectedFailures.Contains(r.FileName)) ? 0 : 1;
