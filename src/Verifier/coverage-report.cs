// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

// Writes the page of the coverage of the contracts, index.html, from the data that the compiler has written for each member.
// Usage: dotnet run --file src/Verifier/coverage-report.cs -- <folder of the data> <folder of the project> <name of the project>
//
// The page has no script and asks nothing from the network: it opens from the disk.

using System.Net;
using System.Text;
using System.Text.Json;

var (folder, project, name) = (args[0], Path.GetFullPath(args[1]), args[2]);
var page = Path.Combine(folder, "index.html");

// Every build writes the file of every member again: one that is older than the last page belongs to a member that no longer exists.
var lastPage = File.Exists(page) ? File.GetLastWriteTimeUtc(page) : DateTime.MinValue;
var members = new List<Member>();
foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
{
    if (File.GetLastWriteTimeUtc(file) < lastPage)
        File.Delete(file);
    else
        members.Add(Read(file));
}

members = [.. members.OrderByDescending(m => m.Missing).ThenBy(m => m.Name, StringComparer.Ordinal)];
var output = new StringBuilder();
output.Append($$"""
    <!DOCTYPE html>
    <html lang="en">
    <head>
    <meta charset="utf-8">
    <meta name="viewport" content="width=device-width, initial-scale=1">
    <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
    <title>{{Encode(name)}}: coverage of the contracts</title>
    <style>
    :root { color-scheme: light dark; --text: light-dark(#1c2230, #dfe4ee); --quiet: light-dark(#5a6478, #98a3b8); --back: light-dark(#fff, #12161f);
      --line: light-dark(#dde2ec, #2b3344); --link: light-dark(#1f4bd8, #8fabff); --missing: light-dark(#ffe1cc, #5b2c10); --missing-line: light-dark(#b34700, #ff9d5c);
      --used: light-dark(#2f7d4f, #6cc592); --target: light-dark(#fff6c9, #3d3a1c) }
    body { margin: 0 auto; max-width: 80rem; padding: 2rem 1rem 6rem; font: 1rem/1.5 system-ui, sans-serif; color: var(--text); background: var(--back) }
    a { color: var(--link) }
    a:focus-visible, summary:focus-visible, pre:focus-visible, .scroll:focus-visible { outline: 3px solid var(--link); outline-offset: 2px }
    h1 { font-size: 1.6rem; margin: 0 } h2 { font-size: 1.2rem; margin: 2.5rem 0 .5rem }
    p { max-width: 46rem; margin: .5rem 0 }
    .scroll { overflow-x: auto }
    table { border-collapse: collapse; width: 100% }
    th, td { text-align: left; padding: .35rem .75rem .35rem 0; border-bottom: 1px solid var(--line); vertical-align: top }
    th { color: var(--quiet); font-weight: 600 }
    td:last-child { white-space: nowrap }
    code, pre { font-family: ui-monospace, Consolas, Menlo, monospace; font-size: .85rem }
    pre { overflow-x: auto; border: 1px solid var(--line); border-radius: 6px; padding: .5rem 0; line-height: 1.55; tab-size: 4 }
    pre > span { display: block; scroll-margin-top: 30vh; min-width: max-content; padding-right: 1rem }
    pre > span:target { background: var(--target) }
    .number { display: inline-block; width: 4.5rem; padding-right: .75rem; text-align: right; color: var(--quiet); text-decoration: none; user-select: none }
    .missing { background: var(--missing); color: inherit; text-decoration: underline wavy var(--missing-line); text-underline-offset: 3px }
    .used { text-decoration: underline dotted var(--used); text-underline-offset: 3px }
    .out { border: 1px dashed var(--quiet) }
    summary { cursor: pointer; font-weight: 600; margin-top: 1rem }
    </style>
    </head>
    <body>
    <h1>{{Encode(name)}}: coverage of the contracts</h1>

    """);

var analyzed = members.Where(m => m.State == "analyzed").ToList();
var gaps = analyzed.Where(m => m.Missing > 0).ToList();
output.Append($"""
    <p>{gaps.Sum(m => m.Missing)} of the {analyzed.Sum(m => m.Values.Count)} values of {analyzed.Count} analyzed members are not described by any contract.</p>
    <p>In the sources: <span class="missing">! not described</span> no contract depends on this value, <span class="used">used</span> at least one contract depends on it,
    <span class="out">not analyzed</span> nothing is known of this member.</p>
    <p><strong>"Used" does not mean "completely specified".</strong> A weak contract can depend on a value without describing all of it, and no tool can report a property that nobody has thought of.</p>

    """);

WriteTable("Values that no contract describes", "Every value of the analyzed members is used by a contract.", gaps,
    m => $"{m.Missing} of {Count(m.Values.Count)}: line {string.Join(", ", m.Values.Where(v => !v.IsUsed).Select(v => v.Location).DistinctBy(l => l.Line).Select(l => GetLink(l, l.Line.ToString())))}");
WriteTable("What the proofs rely on", "Nothing is trusted: no assume, no [NotVerified] member, no contracts for block.",
    members.Where(m => m.State is "notVerified" or "contractsFor").Concat(members.SelectMany(m => m.Assumptions.Select(a => m with { Location = a, State = "assume" }))),
    m => m.State switch { "notVerified" => "[NotVerified]: its contract is not proved", "contractsFor" => "contracts for: not proved here", _ => "assume: a fact without proof" });
WriteTable("Definitions to read", "Every pure function has a postcondition.", members.Where(m => m.State == "noContract" && m.IsPure), _ => "pure, without ensures: only a reader or a test can check it");
WriteTable("Other members that are not analyzed", "None.", members.Where(m => m.State is "notProved" or "unknown" || m.State == "noContract" && !m.IsPure), m => Describe(m.State));
output.Append("<details><summary>The other analyzed members</summary>\n");
WriteTable("Members without any gap", "None.", analyzed.Where(m => m.Missing == 0), m => $"{Count(m.Values.Count)} used");
output.Append("</details>\n");

output.Append("<h2>Sources</h2>\n");
foreach (var file in members.GroupBy(m => m.Location.Path).OrderBy(g => g.Key, StringComparer.Ordinal))
    WriteSource(file.Key, [.. file]);

output.Append("</body>\n</html>\n");
File.WriteAllText(page, output.ToString());

string Encode(string text) => WebUtility.HtmlEncode(text);

string GetName(string path)
{
    var relative = Path.GetRelativePath(project, Path.Combine(project, path));
    return (relative.StartsWith("..", StringComparison.Ordinal) ? path : relative).Replace('\\', '/');
}

string Count(int values) => values == 1 ? "1 value" : $"{values} values";

string GetLink(Location location, string? text = null)
{
    var name = $"{GetName(location.Path)}:{location.Line}";
    return $"<a href=\"#{Uri.EscapeDataString(name)}\">{Encode(text ?? name)}</a>";
}

string Describe(string state) => state switch
{
    "notVerified" => "not analyzed: [NotVerified]",
    "contractsFor" => "not proved here: contracts for",
    "noContract" => "not analyzed: no postcondition",
    "notProved" => "not analyzed: its proof fails",
    "ghost" => "not analyzed: ghost code",
    _ => "not analyzed: the solver found no answer",
};

void WriteTable(string title, string empty, IEnumerable<Member> rows, Func<Member, string> describe)
{
    // The descriptions are HTML: only the names come from the program.
    var list = rows.ToList();
    output.Append($"<h2>{Encode(title)}</h2>\n");
    if (list.Count == 0)
    {
        output.Append($"<p>{Encode(empty)}</p>\n");
        return;
    }

    output.Append("<div class=\"scroll\" tabindex=\"0\"><table>\n<tr><th scope=\"col\">Member</th><th scope=\"col\">State</th><th scope=\"col\">Source</th></tr>\n");
    foreach (var member in list)
        output.Append($"<tr><td><code>{Encode(member.Name)}</code></td><td>{describe(member)}</td><td>{GetLink(member.Location)}</td></tr>\n");

    output.Append("</table></div>\n");
}

void WriteSource(string path, List<Member> declared)
{
    var name = GetName(path);
    var fullPath = Path.Combine(project, path);
    output.Append($"<details open><summary>{Encode(name)}</summary>\n");
    if (!File.Exists(fullPath))
    {
        // A generated file, for example.
        output.Append("<p>This source is not on the disk.</p></details>\n");
        return;
    }

    // The style and the title of each character. A component is inside of its value, which comes first.
    var lines = File.ReadAllText(fullPath).Replace("\r\n", "\n").Split('\n');
    var marks = lines.Select(l => new (string Style, string Title)?[l.Length]).ToArray();
    foreach (var member in declared)
    {
        if (member.State != "analyzed")
            Mark(member.Location, "out", Describe(member.State));

        foreach (var (location, isUsed) in member.Values)
            Mark(location, isUsed ? "used" : "missing", isUsed ? "used by a contract" : "not described by any contract");
    }

    output.Append($"<pre tabindex=\"0\" aria-label=\"{Encode(name)}\">");
    for (int i = 0; i < lines.Length; i++)
    {
        var id = $"{name}:{i + 1}";
        var sign = marks[i].Any(m => m?.Style == "missing") ? "<b title=\"not described by any contract\">!</b> " : "";
        output.Append($"<span id=\"{Encode(id)}\"><a class=\"number\" href=\"#{Uri.EscapeDataString(id)}\">{sign}{i + 1}</a>");
        for (int start = 0, end; start < lines[i].Length; start = end)
        {
            for (end = start + 1; end < lines[i].Length && marks[i][end] == marks[i][start];)
                end++;

            var text = Encode(lines[i][start..end]);
            output.Append(marks[i][start] is var (style, title) ? $"<span class=\"{style}\" title=\"{title}\">{text}</span>" : text);
        }

        output.Append("\n</span>");
    }

    output.Append("</pre></details>\n");

    void Mark(Location location, string style, string title)
    {
        for (int line = location.Line; line <= Math.Min(location.EndLine, lines.Length); line++)
        {
            int start = line == location.Line ? location.Column - 1 : lines[line - 1].TakeWhile(char.IsWhiteSpace).Count();
            int end = Math.Min(line == location.EndLine ? location.EndColumn - 1 : int.MaxValue, lines[line - 1].Length);
            for (int column = start; column < end; column++)
                marks[line - 1][column] = (style, title);
        }
    }
}

static Member Read(string file)
{
    using var document = JsonDocument.Parse(File.ReadAllText(file));
    var root = document.RootElement;
    return new(
        root.GetProperty("member").GetString()!, root.GetProperty("state").GetString()!, root.GetProperty("isPure").GetBoolean(), ReadLocation(root),
        [.. root.GetProperty("values").EnumerateArray().Select(v => (ReadLocation(v), v.GetProperty("isUsed").GetBoolean()))],
        [.. root.GetProperty("assumptions").EnumerateArray().Select(ReadLocation)]);
}

static Location ReadLocation(JsonElement element)
    => new(element.GetProperty("path").GetString()!, Get(element, "line"), Get(element, "column"), Get(element, "endLine"), Get(element, "endColumn"));

static int Get(JsonElement element, string property) => element.GetProperty(property).GetInt32();

internal sealed record Location(string Path, int Line, int Column, int EndLine, int EndColumn);

internal sealed record Member(string Name, string State, bool IsPure, Location Location, List<(Location Location, bool IsUsed)> Values, List<Location> Assumptions)
{
    public int Missing => Values.Count(v => !v.IsUsed);
}
