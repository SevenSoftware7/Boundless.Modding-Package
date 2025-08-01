namespace Seven.Boundless.Modding;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Seven.Boundless.Utility;

public record class UidCache {
	private readonly Dictionary<long, FilePath> _uidToPath = [];
	public IReadOnlyDictionary<long, FilePath> UidToPath => _uidToPath;

	private readonly Dictionary<FilePath, long> _pathToUid = [];
	public IReadOnlyDictionary<FilePath, long> PathToUid => _pathToUid;


	public UidCache() { }

	public UidCache(Godot.FileAccess file) {
		uint count = file.Get32();
		for (uint i = 0; i < count; i++) {
			long uid = (long)file.Get64();
			uint pathSize = file.Get32();
			FilePath path = new(Encoding.UTF8.GetString(file.GetBuffer(pathSize)));

			Add(uid, path);
		}
	}

	public UidCache(Dictionary<long, FilePath> uidToPath) {
		_uidToPath = uidToPath;
		_pathToUid = uidToPath.ToDictionary(
			pair => pair.Value,
			pair => pair.Key
		);
	}
	public UidCache(Dictionary<FilePath, long> pathToUid) {
		_pathToUid = pathToUid;
		_uidToPath = pathToUid.ToDictionary(
			pair => pair.Value,
			pair => pair.Key
		);
	}

	public UidCache(Stream stream) {
		_uidToPath = [];

		byte[] buffer = new byte[8];
		stream.ReadExactly(buffer, 0, 4);
		uint count = BitConverter.ToUInt32(buffer, 0);

		for (uint i = 0; i < count; i++) {
			stream.ReadExactly(buffer, 0, 8);
			long uid = BitConverter.ToInt64(buffer, 0);

			stream.ReadExactly(buffer, 0, 4);
			uint pathSize = BitConverter.ToUInt32(buffer, 0);

			if (buffer.Length < pathSize) {
				buffer = new byte[pathSize];
			}
			stream.ReadExactly(buffer, 0, (int)pathSize);
			FilePath path = new(Encoding.UTF8.GetString(buffer, 0, (int)pathSize));


			Add(uid, path);
		}
	}

	public static UidCache? ParseFile(FilePath path) {
		using GodotFileStream stream = new(path, Godot.FileAccess.ModeFlags.Read);

		return new UidCache(stream);
	}

	public MemoryStream ToStream() {
		MemoryStream memoryStream = new();
		using (BinaryWriter binary = new(memoryStream, Encoding.UTF8, leaveOpen: true)) {
			binary.Write(_uidToPath.Count);
			foreach (KeyValuePair<long, FilePath> pair in _uidToPath) {
				binary.Write(pair.Key);

				byte[] pathBytes = Encoding.UTF8.GetBytes(pair.Value.Url);
				binary.Write(pathBytes.Length);
				binary.Write(pathBytes);
			}
			binary.Flush();
		}

		memoryStream.Position = 0;
		return memoryStream;
	}

	public bool WriteToFile(FilePath path) {
		using MemoryStream memoryStream = ToStream();
		if (memoryStream is null) return false;

		using GodotFileStream fileStream = new(path, Godot.FileAccess.ModeFlags.Write);
		if (fileStream is null) return false;

		using BinaryWriter writer = new(fileStream);
		memoryStream.CopyTo(writer.BaseStream);
		writer.Flush();

		return true;
	}


	public bool TryGetPath(long uid, out FilePath path) {
		return _uidToPath.TryGetValue(uid, out path);
	}
	public bool TryGetUid(FilePath path, out long uid) {
		return _pathToUid.TryGetValue(path, out uid);
	}

	public void Add(long uid, FilePath path) {
		path = path with { Directory = path.Directory with { Protocol = "res" } };
		_uidToPath[uid] = path;
		_pathToUid[path] = uid;
	}

	public void Remove(FilePath path) {
		if (_pathToUid.TryGetValue(path, out long uid)) {
			_uidToPath.Remove(uid);
			_pathToUid.Remove(path);
		}
	}

	public void Remove(long uid) {
		if (_uidToPath.TryGetValue(uid, out FilePath path)) {
			_uidToPath.Remove(uid);
			_pathToUid.Remove(path);
		}
	}

	public void Clear() {
		_uidToPath.Clear();
		_pathToUid.Clear();
	}
}