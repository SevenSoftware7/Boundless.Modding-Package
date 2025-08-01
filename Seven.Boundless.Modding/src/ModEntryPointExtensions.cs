namespace Seven.Boundless.Modding;

using System.Collections.Generic;
using System.Linq;
using System.Reflection;


public static class ModEntryPointExtensions {
	public static IEnumerable<IModInterface> GetModInterfaces(this Assembly modAssembly) =>
		modAssembly.GetTypes()
			.SelectMany(type => type.GetMethods())
			.Where(method => method.IsStatic && method.ReturnType == IModInterface.Type && method.GetParameters().Length == 0)
			.Select(method => method.Invoke(null, null))
			.OfType<IModInterface>();
}