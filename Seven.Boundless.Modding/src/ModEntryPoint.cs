namespace Seven.Boundless.Modding;

using System;
using Seven.Boundless.Persistence;


public interface IModInterface {
	internal static readonly Type Type = typeof(IModInterface);

	public IItemDataProvider? ItemDataProvider { get; }

	public void Start();
	public void Stop();
}