//:property TargetFramework=net10.0

// Local iteration: stage the package in a sibling directory before replacing the installation.
// Run: dotnet run Tools/build-unity-package-then-copy.cs -- <targetDir>

using System.Diagnostics;

if (
	args.Length != 1
	|| string.IsNullOrWhiteSpace(args[0])
	|| args[0] == "--help"
	|| args[0] == "-h"
)
{
	Console.Error.WriteLine(
		"Usage: dotnet run Tools/build-unity-package-then-copy.cs -- <targetDir>"
	);
	Console.Error.WriteLine("  <targetDir>  path of the outdated installed copy to replace.");
	return 2;
}

string repoRoot = FindRepoRoot(Environment.CurrentDirectory);
string source = Path.GetFullPath(Path.Combine(repoRoot, "SecureValue.Unity"));
string target = Path.GetFullPath(args[0].Trim())
	.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

// Destructive-command guards: never delete a drive root, and never delete the
// package source we are about to copy from (the target must be neither the
// source itself, inside it, nor one of its ancestors — deleting the repo root
// would wipe the source too).
string? targetRoot = Path.GetPathRoot(target);
if (target.Length <= (targetRoot?.Length ?? 0))
{
	Console.Error.WriteLine($"Refusing to delete a drive root: {target}");
	return 1;
}
if (IsSameOrInside(target, source) || IsSameOrInside(source, target))
{
	Console.Error.WriteLine($"Refusing: target must not be the package source or overlap it.");
	Console.Error.WriteLine($"  source: {source}");
	Console.Error.WriteLine($"  target: {target}");
	return 1;
}
if (!Directory.Exists(source))
{
	Console.Error.WriteLine($"Package source not found: {source}");
	return 1;
}
string? parent = Path.GetDirectoryName(target);
if (parent is null || !Directory.Exists(parent))
{
	Console.Error.WriteLine($"Target parent directory does not exist: {parent}");
	return 1;
}

// Stage first so a staging failure leaves the installed copy untouched.
if (
	Run("dotnet", $"run \"{Path.Combine(repoRoot, "Tools", "build-unity-package.cs")}\"", repoRoot)
	!= 0
)
{
	Console.Error.WriteLine("Unity package staging failed; target left untouched.");
	return 1;
}

string staging = Path.Combine(parent, $".securevalue-stage-{Guid.NewGuid():N}");
string backup = Path.Combine(parent, $".securevalue-backup-{Guid.NewGuid():N}");
int copied = 0;
Directory.CreateDirectory(staging);
try
{
	foreach (string dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
	{
		Directory.CreateDirectory(Path.Combine(staging, Path.GetRelativePath(source, dir)));
	}
	foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
	{
		File.Copy(file, Path.Combine(staging, Path.GetRelativePath(source, file)));
		copied++;
	}

	bool hadDirectory = Directory.Exists(target);
	bool hadFile = !hadDirectory && File.Exists(target);
	if (hadDirectory)
	{
		Directory.Move(target, backup);
	}
	else if (hadFile)
	{
		File.Move(target, backup);
	}
	try
	{
		Directory.Move(staging, target);
	}
	catch
	{
		// If restoration itself fails, leave the previous installation at the reported path.
		Console.Error.WriteLine($"Replacement failed for {target}.");
		if (hadDirectory || hadFile)
		{
			Console.Error.WriteLine($"Restoring the previous installation from {backup}.");
			if (hadDirectory)
			{
				Directory.Move(backup, target);
			}
			else
			{
				File.Move(backup, target);
			}
		}
		throw;
	}
	if (hadDirectory || hadFile)
	{
		CleanTemporaryCopy(backup);
	}
}
finally
{
	if (Directory.Exists(staging))
	{
		CleanTemporaryCopy(staging);
	}
}

Console.WriteLine($"copied {copied} files to {target}");
return 0;

static void CleanTemporaryCopy(string path)
{
	try
	{
		DeleteEntry(path);
	}
	catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
	{
		Console.Error.WriteLine($"Could not clean up {path}: {ex.Message}");
	}
}

static void DeleteEntry(string path)
{
	FileAttributes attributes = File.GetAttributes(path);
	bool directory = (attributes & FileAttributes.Directory) != 0;
	if ((attributes & FileAttributes.ReparsePoint) == 0)
	{
		if (directory)
		{
			foreach (string entry in Directory.EnumerateFileSystemEntries(path))
			{
				DeleteEntry(entry);
			}
		}
		if ((attributes & FileAttributes.ReadOnly) != 0)
		{
			File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
		}
	}
	if (directory)
	{
		Directory.Delete(path);
	}
	else
	{
		File.Delete(path);
	}
}

static bool IsSameOrInside(string path, string dir) =>
	path.Equals(dir, StringComparison.OrdinalIgnoreCase)
	|| path.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

static int Run(string cmd, string arguments, string workDir)
{
	var psi = new ProcessStartInfo(cmd, arguments)
	{
		UseShellExecute = false,
		WorkingDirectory = workDir,
	};
	using var proc = Process.Start(psi)!;
	proc.WaitForExit();
	return proc.ExitCode;
}

static string FindRepoRoot(string start)
{
	string? dir = start;

	while (dir is not null)
	{
		if (File.Exists(Path.Combine(dir, "SecureValue.slnx")))
		{
			return dir;
		}

		dir = Path.GetDirectoryName(dir);
	}

	throw new InvalidOperationException(
		$"Could not locate SecureValue.slnx upward from '{start}'. Run from inside the repo."
	);
}
