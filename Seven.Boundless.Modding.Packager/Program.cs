namespace Seven.Boundless.Modding.Packager;

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Exceptions;
using Microsoft.Build.Framework;
using Microsoft.Build.Locator;
using Microsoft.Build.Logging;
using Seven.Boundless.Modding;
using Seven.Boundless.Utility;


internal partial class Program {
	[GeneratedRegex(@"^project/assembly_name\s*=\s*""?(.*?)""?$", RegexOptions.Multiline)]
	private static partial Regex GodotProjectAssemblyRegex();

	[GeneratedRegex(@"^config/name\s*=\s*""?(.*?)""?$", RegexOptions.Multiline)]
	private static partial Regex GodotProjectNameRegex();


	private static async Task<int> Main(string[] args) {
		if (!MSBuildLocator.IsRegistered) {
			MSBuildLocator.AllowQueryAllRuntimeVersions = true;
			List<VisualStudioInstance> instances = [.. MSBuildLocator.QueryVisualStudioInstances()];

			VisualStudioInstance selected = instances.OrderByDescending(i => i.Version).First();
			Console.WriteLine("MSBuild registered from: " + selected.MSBuildPath);

			MSBuildLocator.RegisterInstance(selected);
		}


		Option<FileInfo[]> projectsOption = new(["--projects", "-P"], "List of Godot project.godot files");
		Option<FileInfo?> godotExeOption = new(["--godot", "-g"], getDefaultValue: static () => null, description: "Path to the Godot executable");
		Option<DirectoryInfo> outputOption = new(["--output", "-o"], getDefaultValue: static () => new("./mod/"), description: "Output folder for .dll and .pck files");
		Option<string?> authorOption = new(["--author", "-a"], getDefaultValue: static () => null, description: "Author name to include in the mod manifest");
		Option<string?> versionOption = new(["--project-version", "-v"], getDefaultValue: static () => null, description: "Version to include in the mod manifest");
		Option<string?> descriptionOption = new(["--description", "-d"], getDefaultValue: static () => null, description: "Description to include in the mod manifest");
		Option<bool> packOption = new(["--pack", "-p"], getDefaultValue: static () => false, description: "Whether to pack the Mod into a .zip file");

		RootCommand? rootCommand = new("Godot Mod Packager") {
			projectsOption,
			godotExeOption,
			outputOption,
			authorOption,
			versionOption,
			descriptionOption,
			packOption
		};

		rootCommand.SetHandler(Execute, projectsOption, godotExeOption, outputOption, authorOption, versionOption, descriptionOption, packOption);

		return await rootCommand.InvokeAsync(args);
	}

	private static void Execute(FileInfo[] godotProjects, FileInfo? godotExe, DirectoryInfo outputPath, string? author, string? version, string? description, bool pack) {
		foreach (FileInfo godotProject in godotProjects) {
			DirectoryInfo projectDir = new(godotProject.DirectoryName ?? throw new ArgumentException("Invalid project.godot file path."));
			string projectFileContents = File.ReadAllText(godotProject.FullName);

			if (godotExe is null) {
				// Try to find Godot executable in PATH
				godotExe = new FileInfo("godot");
				if (!godotExe.Exists) {
					Console.WriteLine("Godot executable not found. Please specify the path using --godot option.");
					return;
				}
			}
			else if (!godotExe.Exists) {
				Console.WriteLine($"Godot executable not found at {godotExe.FullName}");
				return;
			}

			Match? nameMatch = GodotProjectNameRegex().Match(projectFileContents);
			string? projectName = nameMatch?.Groups[1].Value;
			if (string.IsNullOrWhiteSpace(projectName)) {
				Console.WriteLine("Failed to find project name in project.godot");
				continue;
			}

			DirectoryInfo filesOutputDir = new(Path.Combine(outputPath.FullName, projectName));
			if (!filesOutputDir.Exists) {
				filesOutputDir.Create();
			}

			// Step 1: Extract csproj info and build
			if (!TryProcessCsproj(
				projectFileContents,
				projectDir,
				ref author,
				ref version,
				ref description,
				out string? assemblyName,
				out Project? csproj
			))
				continue;

			Console.WriteLine(csproj);
			continue;


			// Step 2: Build the csproj and copy DLLs
			TryBuildAndCopyAssemblies(csproj, assemblyName, filesOutputDir, out var buildOutput);

			// Step 3: Pack assets into .pck file
			TryPackAssets(godotExe, projectDir, projectName, filesOutputDir, out FilePath? pckFilePath);

			// Step 4: Create mod manifest
			CreateModManifest(projectName, version, author, description, buildOutput?.ProjectDllPath.FullFileName, pckFilePath?.FullFileName, filesOutputDir);

			// Step 5: Optionally pack everything into a .zip file
			if (pack) {
				string zipFileName = $"{ToPascalCase(projectName)}.zip";
				string zipFilePath = Path.Combine(outputPath.FullName, zipFileName);
				if (File.Exists(zipFilePath)) {
					File.Delete(zipFilePath);
				}

				string[] files = Directory.GetFiles(filesOutputDir.FullName, "*", SearchOption.AllDirectories);

				using (ZipArchive zipArchive = ZipFile.Open(zipFilePath, ZipArchiveMode.Create)) {
					foreach (string filePath in files) {
						string relativePath = Path.GetRelativePath(filesOutputDir.FullName, filePath);
						zipArchive.CreateEntryFromFile(filePath, relativePath, CompressionLevel.Optimal);
					}
				}

				filesOutputDir.Delete(true);

				Console.WriteLine($"Successfully created mod package: {zipFilePath}");
			}
		}
	}

	private static bool TryProcessCsproj(
		string projectFileContents,
		DirectoryInfo projectDir,
		[NotNullWhen(true)] ref string? author,
		[NotNullWhen(true)] ref string? version,
		[NotNullWhen(true)] ref string? description,
		[NotNullWhen(true)] out string? assemblyName,
		[NotNullWhen(true)] out Project? csproj
	) {
		csproj = default;

		Match? assemblyMatch = GodotProjectAssemblyRegex().Match(projectFileContents);
		assemblyName = assemblyMatch?.Groups[1].Value;
		if (string.IsNullOrWhiteSpace(assemblyName)) {
			Console.WriteLine("Failed to find assembly name in project.godot");
			return false;
		}

		FileInfo? csprojPath = projectDir.GetFiles($"{assemblyName}.csproj", SearchOption.TopDirectoryOnly).FirstOrDefault();
		if (csprojPath is null) {
			Console.WriteLine($"No .csproj file found for {assemblyName} in {projectDir}");
			return false;
		}


		// Step 2: Prepare build
		Dictionary<string, string> globalProps = new() {
			["Configuration"] = "Release",
			["Platform"] = "AnyCPU",
		};

		ProjectCollection pc = new(globalProps);
		csproj = null!;

		try {
			Console.WriteLine($"Loading project: {csprojPath} ...");
			csproj = pc.LoadProject(csprojPath.FullName);
		}
		catch (InvalidProjectFileException ex) {
			Console.Error.WriteLine("Failed to load project:");
			Console.Error.WriteLine(ex.Message);
			return false;
		}


		if (string.IsNullOrWhiteSpace(author)) {
			author = csproj.GetPropertyValue("Authors");
			if (string.IsNullOrWhiteSpace(author)) {
				Console.Error.WriteLine($"Could not find Project Author in {csprojPath}.");
				return false;
			}
		}

		if (string.IsNullOrWhiteSpace(version)) {
			version = csproj.GetPropertyValue("Version");
			if (string.IsNullOrWhiteSpace(version)) {
				Console.Error.WriteLine($"Could not find Project version in {csprojPath}.");
				return false;
			}
		}

		if (string.IsNullOrWhiteSpace(description)) {
			description = csproj.GetPropertyValue("Description");
			if (string.IsNullOrWhiteSpace(description)) description = string.Empty;
		}

		return true;
	}

	private static bool TryBuildAndCopyAssemblies(
		Project csproj,
		string assemblyName,
		DirectoryInfo output,
		[NotNullWhen(true)] out (FilePath ProjectDllPath, FilePath[] AccessoryDllPaths)? buildOutput
	) {
		buildOutput = default;

		Console.WriteLine($"Building {assemblyName}.csproj ...");
		var buildResult = BuildGodotCsproj(csproj);
		if (buildResult is null) {
			Console.WriteLine($"No DLL found for {assemblyName}");
			return false;
		}

		string assembliesPath = Path.Combine(output.FullName, "Assemblies");
		Directory.CreateDirectory(assembliesPath);

		string destPath = Path.Combine(assembliesPath, buildResult.Value.projectDll.FullFileName);
		File.Copy(buildResult.Value.projectDll.Path, destPath, overwrite: true);
		foreach (FilePath accessoryDll in buildResult.Value.accessoryDlls) {
			string accessoryDestPath = Path.Combine(assembliesPath, accessoryDll.FullFileName);
			File.Copy(accessoryDll.Path, accessoryDestPath, overwrite: true);
		}

		Console.WriteLine($"Successfully built {csproj} to {assembliesPath}");
		buildOutput = (buildResult.Value.projectDll, buildResult.Value.accessoryDlls);
		return true;
	}

	private static bool TryPackAssets(
		FileInfo godotExe,
		DirectoryInfo projectDir,
		string projectName,
		DirectoryInfo output,
		[NotNullWhen(true)] out FilePath? pckFilePath
	) {
		string assetsPath = Path.Combine(output.FullName, "Assets");
		Directory.CreateDirectory(assetsPath);

		string pckFileName = $"{projectName}.pck";
		pckFilePath = new(Path.Combine(assetsPath, pckFileName));

		ProcessStartInfo psi = new(godotExe.FullName, $"--headless --path \"{projectDir}\" --export-pack \"Windows Desktop\" \"{pckFilePath.Value.Path}\"");
		int packResult = RunProcess(psi);
		if (packResult != 0) {
			Console.WriteLine($"Failed to pack assets for {projectName}");
			return false;
		}

		Console.WriteLine($"Successfully packed assets into {assetsPath}");
		return true;
	}

	private static ModManifest CreateModManifest(
		string projectName,
		string version,
		string author,
		string description,
		string? dllFileName,
		string? pckFileName,
		DirectoryInfo outputPath
	) {
		string pascalCaseProjectName = ToPascalCase(projectName);
		string modManifestPath = Path.Combine(outputPath.FullName, $"{pascalCaseProjectName}.mod.yaml");

		ModManifest modManifest = new() {
			Name = projectName,
			Version = version,
			Author = author,
			Description = description,
			AssemblyPaths = dllFileName is not null ? [new FilePath($"Assemblies/{dllFileName}")] : [],
			AssetPaths = pckFileName is not null ? [new FilePath($"Assets/{pckFileName}")] : [],
		};

		File.WriteAllText(modManifestPath, ModManifest.ToYaml(modManifest));

		return modManifest;
	}

	private static string ToPascalCase(string projectName) {
		if (string.IsNullOrWhiteSpace(projectName)) {
			throw new ArgumentException("Project name cannot be null or empty.", nameof(projectName));
		}
		string[] words = projectName.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries);
		if (words.Length == 0) return string.Empty;

		string pascalCase = string.Concat(words.Select(static w => char.ToUpper(w[0]) + w[1..]));
		return pascalCase;
	}

	private static (FilePath projectDll, FilePath[] accessoryDlls)? BuildGodotCsproj(Project csproj) {
		// string projectDir = path.DirectoryName ?? throw new ArgumentException("Invalid project file path.");
		// string assemblyName = Path.GetFileNameWithoutExtension(path.Name);

		// ProcessStartInfo psi = new("dotnet") {
		// 	WorkingDirectory = path.DirectoryName,
		// };
		// psi.EnvironmentVariables.Remove("DOTNET_ROOT");
		// psi.EnvironmentVariables.Remove("MSBUILD_EXE_PATH");

		// psi.Arguments = "--version";
		// RunProcess(psi);

		// psi.Arguments = $"publish \"{path}\" -c Release -v normal";
		// int buildResult = RunProcess(psi);
		// if (buildResult != 0) {
		// 	Console.WriteLine($"Failed to build {assemblyName}");
		// 	return null;
		// }

		ConsoleLogger logger = new(LoggerVerbosity.Normal);
		Console.WriteLine("Building...");

		if (!csproj.Build(logger)) {
			Console.Error.WriteLine($"Could not build project {csproj.FullPath}");
			return null;
		}

		return null;

		// string tempBinDir = Path.Combine(projectDir, ".godot", "mono", "temp", "bin", "Release", "publish");
		// if (!Directory.Exists(tempBinDir)) {
		// 	Console.WriteLine($"Build output directory not found: {tempBinDir}");
		// 	return null;
		// }

		// FilePath[] dllFiles = [..
		// 	Directory.GetFiles(tempBinDir, "*.dll", SearchOption.AllDirectories)
		// 		.Select(filePath => new FilePath(filePath))
		// ];
		// FilePath? projectDll = dllFiles.FirstOrDefault(file => file.FileName == assemblyName);
		// if (!projectDll.HasValue) return null;

		// Console.WriteLine($"Found project DLL: {projectDll.Value}");

		// dllFiles = [.. dllFiles.Where(file => Path.GetFileNameWithoutExtension(file) != assemblyName)];

		// return (projectDll.Value, dllFiles);
	}

	private static int RunProcess(in ProcessStartInfo psi) {
		psi.RedirectStandardOutput = true;
		psi.RedirectStandardError = true;
		psi.UseShellExecute = false;
		using Process? proc = Process.Start(psi);

		if (proc != null) {
			proc.OutputDataReceived += static (sender, e) => { if (e.Data is not null) Console.WriteLine(e.Data); };
			proc.ErrorDataReceived += static (sender, e) => { if (e.Data is not null) Console.Error.WriteLine(e.Data); };
			proc.BeginOutputReadLine();
			proc.BeginErrorReadLine();
			proc.WaitForExit();

			return proc.ExitCode;
		}

		return -1;
	}
}