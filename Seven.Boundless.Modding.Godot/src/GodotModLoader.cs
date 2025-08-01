namespace Seven.Boundless.Modding;

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Godot;
using Seven.Boundless.Utility;

public class GodotModLoader {
	private static readonly DirectoryPath ModDirectoryName = new("mods");
	private static readonly DirectoryPath UserModsPath = ModDirectoryName with { Protocol = "user" };
	private static readonly DirectoryPath InternalModsPath = ModDirectoryName with { Protocol = "res" };


	private readonly FilePath GlobalCacheBackupPath = new("res://.godot/uid_cache.backup.bin");
	private readonly FilePath GlobalCachePath = new("res://.godot/uid_cache.bin");
	private readonly UidCache _globalCache;
	public UidCache AdditionalCache { get; private set; }


	public GodotModLoader() {
		_globalCache = OpenGlobalCache();
		AdditionalCache = new();
	}

	public PckFile LoadPckFile(Stream contents) {
		using BinaryReader reader = new(contents);

		return new(reader, this);
	}

	private static GodotModInfo? LoadModManifest(Stream manifestStream, FilePath modFile, FilePath manifestPath) {
		string manifestContents;
		using (StreamReader reader = new(manifestStream)) {
			manifestContents = reader.ReadToEnd();
		}
		ModManifest? loadedManifest = ModManifest.FromYaml(manifestContents);
		if (loadedManifest is null) return null;

		return new GodotModInfo(
			modFile,
			manifestPath,
			loadedManifest
		);
	}
	private static GodotModInfo[] ReadModFile(Stream zipStream, FilePath modFile) {
		using ZipArchive zipReader = new(zipStream, ZipArchiveMode.Read, true);

#pragma warning disable IDE0305 // Simplify collection initialization

		return zipReader.Entries
			.Where(entry => entry.Name.EndsWith("mod.yaml", StringComparison.OrdinalIgnoreCase))
			.Select(entry => {
				using Stream entryStream = entry.Open();
				return LoadModManifest(entryStream, modFile, new(entry.FullName));
			})
			.Where(manifest => manifest.HasValue)
			.Select(manifest => manifest!.Value)
			.ToArray(); // Eager Load, the zip stream will be disposed after this

#pragma warning restore IDE0305 // Simplify collection initialization

	}
	private static GodotModInfo[] ReadModFile(FilePath modFile) {
		modFile = modFile with { Extension = "zip" };
		using GodotFileStream zipStream = new(modFile, Godot.FileAccess.ModeFlags.Read);

		return ReadModFile(zipStream, modFile);
	}
	public GodotMod? LoadMod(GodotModInfo metaData) => GodotMod.Load(metaData, this);

	private UidCache OpenGlobalCache() {
		if (Godot.FileAccess.FileExists(GlobalCacheBackupPath)) {
			UidCache? backupCache = UidCache.ParseFile(GlobalCacheBackupPath);
			backupCache?.WriteToFile(GlobalCachePath);
			return backupCache ?? new UidCache();
		}

		if (Godot.FileAccess.FileExists(GlobalCachePath)) {
			UidCache? cache = UidCache.ParseFile(GlobalCachePath);
			cache?.WriteToFile(GlobalCacheBackupPath);
			return cache ?? new UidCache();
		}

		return new UidCache();
	}
	public void UpdateGlobalCache() {
		UidCache mergedCache = new(_globalCache.UidToPath
			.Concat(AdditionalCache.UidToPath)
			.GroupBy(kvp => kvp.Key)
			.ToDictionary(group => group.Key, group => group.Last().Value));

		using MemoryStream memoryStream = mergedCache.ToStream();
		if (memoryStream is null) return;

		using GodotFileStream zipStream = new(GlobalCachePath, Godot.FileAccess.ModeFlags.Write);
		if (zipStream is null) return;

		using BinaryWriter file = new(zipStream);
		memoryStream.CopyTo(file.BaseStream);
		file.Flush();
	}


	public static IEnumerable<GodotModInfo> ReadUserModFile(string fileName) =>
		ReadModFile(UserModsPath.CombineFile(fileName));

	public static IEnumerable<GodotModInfo> ReadInternalModFile(string fileName) =>
		ReadModFile(InternalModsPath.CombineFile(fileName));

	public static IEnumerable<GodotModInfo> ReadAllUserMods() {
		IEnumerable<string> modFileNames = DirAccess.GetFilesAt(UserModsPath)
			.Where(file => file.EndsWith("zip", StringComparison.OrdinalIgnoreCase));
		return modFileNames.SelectMany(ReadUserModFile);
	}

	public static IEnumerable<GodotModInfo> ReadAllInternalMods() {
		IEnumerable<string> modFileNames = DirAccess.GetFilesAt(InternalModsPath)
			.Where(file => file.EndsWith("zip", StringComparison.OrdinalIgnoreCase));
		return modFileNames.SelectMany(ReadInternalModFile);
	}

#pragma warning disable IDE0305 // Simplify collection initialization

	public IEnumerable<GodotMod> LoadUserModFile(string fileName) =>
		ReadUserModFile(fileName)
			.Select(LoadMod)
			.Where(mod => mod is not null)
			.Select(mod => mod!)
			.ToArray(); // Eager Load, the zip stream will be disposed after this

	public IEnumerable<GodotMod> LoadInternalModFile(string fileName) =>
		ReadInternalModFile(fileName)
			.Select(LoadMod)
			.Where(mod => mod is not null)
			.Select(mod => mod!)
			.ToArray(); // Eager Load, the zip stream will be disposed after this

	public IEnumerable<GodotMod> LoadAllUserMods() =>
		ReadAllUserMods()
			.Select(LoadMod)
			.Where(mod => mod is not null)
			.Select(mod => mod!)
			.ToArray(); // Eager Load, the zip stream will be disposed after this


	public IEnumerable<GodotMod> LoadAllInternalMods() =>
		ReadAllInternalMods()
			.Select(LoadMod)
			.Where(mod => mod is not null)
			.Select(mod => mod!)
			.ToArray(); // Eager Load, the zip stream will be disposed after this

#pragma warning restore IDE0305 // Simplify collection initialization

}