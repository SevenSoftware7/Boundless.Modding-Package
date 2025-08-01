namespace Seven.Boundless.Modding;

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Godot;
using Seven.Boundless.Utility;


public class GodotMod : IDisposable {

	internal static readonly Dictionary<GodotModInfo, GodotMod> LoadedModsDictionary = [];
	public static IEnumerable<GodotMod> LoadedMods => LoadedModsDictionary.Values;
	private static readonly DirectoryPath ModAssetsPath = new("res://ModAssets/");

	private bool _disposed = false;
	private bool _started = false;
	private GodotFileStream _modFileStream;

	private readonly GodotModLoader _modLoader;
	public GodotModInfo Info { get; init; }

	public (Assembly, AssemblyLoadContext)[] Assemblies { get; private set; } = [];
	public IModInterface[] ModInterfaces { get; private set; } = [];

	public PckFile[] AssetPacks { get; private set; } = [];


	internal static GodotMod? Load(GodotModInfo metaData, GodotModLoader _modLoader) {
		ref GodotMod? mod = ref CollectionsMarshal.GetValueRefOrAddDefault(LoadedModsDictionary, metaData, out bool exists);
		if (exists) return mod;

		if (Engine.IsEditorHint()) {
			throw new InvalidOperationException("Cannot load mods in the editor.");
		}
		return mod = new GodotMod(metaData, _modLoader);
	}
	private GodotMod(in GodotModInfo info, GodotModLoader modLoader) {
		_modLoader = modLoader;
		Info = info;

		_modFileStream = new(info.ZipPath, Godot.FileAccess.ModeFlags.Read);


		Assemblies = [..
			info.Manifest.AssemblyPaths
				.Select(path => LoadAssembly(_modFileStream, path))
				.OfType<(Assembly, AssemblyLoadContext)>()
		];

		AssetPacks = [..
			info.Manifest.AssetPaths
				.Select(path => LoadAssetPack(_modFileStream, path))
				.OfType<PckFile>()
		];


		ModInterfaces = [..
			Assemblies
				.Select(pair => pair.Item1)
				.SelectMany(assembly => assembly.GetModInterfaces())
		];

	}

	~GodotMod() {
		Dispose(false);
	}
	public void Dispose() {
		Dispose(true);
		GC.SuppressFinalize(this);
	}
	private void Dispose(bool disposing) {
		if (_disposed) return;
		_disposed = true;

		LoadedModsDictionary.Remove(Info);


		Stop();

		foreach ((_, AssemblyLoadContext context) in Assemblies) {
			context.Unload();
		}

		Assemblies = null!;
		ModInterfaces = null!;

		AssetPacks = null!;

		if (disposing) {
			_modFileStream.Dispose();
		}
		_modFileStream = null!;
	}

	public void Unload() => Dispose();


	private (Assembly, AssemblyLoadContext)? LoadAssembly(Stream zipStream, FilePath assemblyPath) {
		assemblyPath = assemblyPath with { Directory = assemblyPath.Directory with { Protocol = string.Empty} };
		if (string.IsNullOrEmpty(assemblyPath.Path)) return null;

		ZipFileAssemblyLoadContext assemblyLoadContext = new(zipStream, assemblyPath.Directory);
		if (assemblyLoadContext.GetEntry(assemblyPath) is not ZipArchiveEntry entry) {
			GD.PrintErr($"[Boundless.Modding]: Assembly {assemblyPath} not found in mod");
			return null;
		}

		using MemoryStream memoryStream = entry.ToMemoryStream();

		return (assemblyLoadContext.LoadFromStream(memoryStream), assemblyLoadContext);
	}
	private PckFile? LoadAssetPack(Stream zipStream, FilePath assetPackPath) {
		assetPackPath = assetPackPath with { Directory = assetPackPath.Directory with { Protocol = string.Empty} };
		if (string.IsNullOrEmpty(assetPackPath.Path)) return null;

		using ZipArchive zipArchive = new(zipStream, ZipArchiveMode.Read, true);
		if (zipArchive.GetEntry(assetPackPath) is not ZipArchiveEntry entry) {
			GD.PrintErr($"[Boundless.Modding]: Asset pack {assetPackPath} not found in mod");
			return null;
		}

		using Stream stream = entry.Open();
		using MemoryStream memoryStream = new();
		stream.CopyTo(memoryStream);
		memoryStream.Position = 0;

		return _modLoader.LoadPckFile(memoryStream);
	}

	public void Start() {
		if (_disposed) return;
		if (_started) return;
		_started = true;


		GD.Print($"[Boundless.Modding]: Starting mod {Info.Manifest.Name}");

		DirectoryPath installPath = ModAssetsPath.CombineDirectory(Info.Manifest.Name);
		foreach (PckFile assetPack in AssetPacks) {
			assetPack.Install(installPath);
		}
		foreach (IModInterface modInterface in ModInterfaces) {
			modInterface.Start();
		}

		GD.Print($"[Boundless.Modding]: Started mod {Info.Manifest.Name}");
	}
	public void Stop() {
		if (!_started) return;
		_started = false;


		GD.Print($"[Boundless.Modding]: Stopping mod {Info.Manifest.Name}");

		foreach (IModInterface modInterface in ModInterfaces) {
			modInterface.Stop();
		}
		foreach (PckFile assetPack in AssetPacks) {
			assetPack.Uninstall();
		}

		GD.Print($"[Boundless.Modding]: Stopped mod {Info.Manifest.Name}");
	}
}