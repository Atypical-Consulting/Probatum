#!/usr/bin/env bash
# Checks a package of Probatum the way a user meets it: a new project that references it proves the sample Bank and runs it, and the
# wrong implementation of the sample does not compile. Usage: smoke-package.sh <folder of the .nupkg> <version>
set -euo pipefail

# pwd -W gives a Windows path under Git Bash, which dotnet needs for a local source.
packages="$(cd "$1" && { pwd -W 2>/dev/null || pwd; })"
version="$2"
repository="$(cd "$(dirname "$0")/../.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

cat > "$work/nuget.config" << XML
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="$packages" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <config><add key="globalPackagesFolder" value="$work/packages" /></config>
</configuration>
XML
mkdir "$work/app"
cp "$repository"/samples/Bank/*.cs "$work/app/"
# Statements of the specification inside a body, which the .NET analyzers of the project also read.
cat > "$work/app/Sum.cs" << 'CS'
public static class Sum
{
    public static int UpTo(int n)
        requires 0 <= n && n <= 1000
        ensures result == n * (n + 1) / 2
    {
        ghost int start = n;
        int total = 0;
        for (int i = 1; i <= n; i++)
            invariant 1 <= i && i <= n + 1
            invariant total == (i - 1) * i / 2
        {
            total += i;
        }
        assert start == n;
        return total;
    }
}
CS
cat > "$work/app/app.csproj" << XML
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <VerifyContracts>true</VerifyContracts>
    <AnalysisLevel>latest-all</AnalysisLevel>
    <ProbatumSolverDirectory>$work/z3/</ProbatumSolverDirectory>
    <DefineConstants Condition="'\$(Bug)' == 'true'">\$(DefineConstants);BUG</DefineConstants>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Probatum" Version="$version" PrivateAssets="all" />
  </ItemGroup>
</Project>
XML

cd "$work"
dotnet run --project app
if output=$(dotnet build app -p:Bug=true 2>&1); then
  echo "The wrong implementation compiles with the package"
  exit 1
fi
grep "error FV0011" <<< "$output"
echo "The package proves the sample and refuses the wrong implementation."
