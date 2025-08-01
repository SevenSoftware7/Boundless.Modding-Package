namespace Seven.Boundless.Modding;

using System;
using Seven.Boundless.Utility;


public struct GodotModInfo : IEquatable<GodotModInfo> {
	public FilePath ZipPath;
	public FilePath ManifestPath;
	public ModManifest Manifest;

	public GodotModInfo(in FilePath zipPath, in FilePath manifestPath, in ModManifest manifest) {
		ZipPath = zipPath;
		ManifestPath = manifestPath;
		Manifest = manifest;
	}

	public readonly bool Equals(GodotModInfo other) => Manifest.Equals(other.Manifest);
	public static bool operator ==(in GodotModInfo left, in GodotModInfo right) => left.Equals(right);
	public static bool operator !=(in GodotModInfo left, in GodotModInfo right) => !(left == right);
	public override readonly bool Equals(object? obj) => obj is GodotModInfo info && Equals(info);

	public override readonly int GetHashCode() => Manifest.GetHashCode();
}