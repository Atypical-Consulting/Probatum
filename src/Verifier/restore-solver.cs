// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

// Downloads the version of Z3 that the proofs are pinned to, checks it, and extracts it into artifacts/z3.
// Usage: dotnet run --file src/Verifier/restore-solver.cs [directory]
// Without a directory, the solver goes to artifacts/z3/<version>; the NuGet package gives a directory in the cache of the user.
//
// The Python wheels are used because their Linux build runs on every distribution since glibc 2.27.

using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

const string Version = "5.5.0";

var (wheel, hash) = (OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), RuntimeInformation.OSArchitecture) switch
{
    (true, _, Architecture.X64) => ("win_amd64", "da263914d924fae7893d4c85a6fcecfe5fd114a6db44919d38ed7b7ff7efef5c"),
    (true, _, Architecture.Arm64) => ("win_arm64", "bbd26dcdadf3e40f234fa51680298602831746741edb5346a55b6ee898d2834a"),
    (_, true, Architecture.X64) => ("macosx_13_0_x86_64", "a48f023c77cbd15a9b1a91289e72a4cf186670478a06434e1bc77c98c76b2374"),
    (_, true, Architecture.Arm64) => ("macosx_13_0_arm64", "e891d3a0e31f5899d3beed8345b4565787cb59d9e2bb205ec86a776674096e89"),
    (_, _, Architecture.X64) => ("manylinux_2_27_x86_64", "fd14a8733748c4e5a6f8aa458ab592753436c97ee0900a17bcfd6f618bc7d060"),
    (_, _, Architecture.Arm64) => ("manylinux_2_38_aarch64", "c5b8e9128dc835a341ab603541e8439af2c8643ee90900f77dc37e8edd6442f4"),
    var (_, _, architecture) => throw new PlatformNotSupportedException($"No Z3 build is pinned for {architecture}."),
};

var directory = Path.GetFullPath(args.Length > 0 ? Path.Combine(args[0], Version) : Path.Combine(GetSourceDirectory(), "..", "..", "artifacts", "z3", Version));
var executable = Path.Combine(directory, OperatingSystem.IsWindows() ? "z3.exe" : "z3");
if (File.Exists(executable))
{
    Console.WriteLine(executable);
    return;
}

using var client = new HttpClient();
var content = await client.GetByteArrayAsync($"https://github.com/Z3Prover/z3/releases/download/z3-{Version}/z3_solver-{Version}.0-py3-none-{wheel}.whl");
if (Convert.ToHexStringLower(SHA256.HashData(content)) != hash)
    throw new InvalidDataException("The downloaded solver does not have the expected SHA-256 hash.");

using var archive = new ZipArchive(new MemoryStream(content));
var entry = archive.Entries.Single(e => e.FullName.EndsWith("/bin/" + Path.GetFileName(executable), StringComparison.Ordinal));
Directory.CreateDirectory(directory);

// The move makes the file appear at once, for the builds that run at the same time.
var temporary = executable + "." + Environment.ProcessId;
entry.ExtractToFile(temporary, overwrite: true);
if (!OperatingSystem.IsWindows())
    File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

File.Move(temporary, executable, overwrite: true);
Console.WriteLine(executable);

static string GetSourceDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
