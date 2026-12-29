using System.Reflection;

namespace TSharpWorkbench.Tests.Infrastructure;

internal static class FrameworkPackageVersion
{
    internal static string Expected => typeof(FrameworkPackageVersion).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "TSharpVisionVersion").Value!;
}
