using System.Runtime.InteropServices;
using Xunit;

namespace TSharpWorkbench.Tests.Core;

/// <summary>On Linux and macOS the apphost of a framework-dependent .NET application is a native ELF or Mach-O image, not a PE file.
/// Inspection and preparation must accept it as the executable (CI run 52532931392: "SemanticTarget is not a Windows or .NET
/// executable" on linux-x64, osx-x64 and osx-arm64). Headers are synthesized, so this runs on every OS.</summary>
public sealed class UnixAppHostTests
{
    private static byte[] Elf(ushort type, ushort machine, byte cls = 2, byte data = 1)
    {
        var h = new byte[64];
        h[0] = 0x7F; h[1] = (byte)'E'; h[2] = (byte)'L'; h[3] = (byte)'F'; h[4] = cls; h[5] = data; h[6] = 1;
        BitConverter.TryWriteBytes(h.AsSpan(16), type); BitConverter.TryWriteBytes(h.AsSpan(18), machine);
        return h;
    }
    private static byte[] MachO(uint cpu, uint fileType)
    {
        var h = new byte[64];
        BitConverter.TryWriteBytes(h.AsSpan(0), 0xFEEDFACFu); BitConverter.TryWriteBytes(h.AsSpan(4), cpu); BitConverter.TryWriteBytes(h.AsSpan(12), fileType);
        return h;
    }
    private static (string, Architecture?)? Read(byte[] bytes) { using var s = new MemoryStream(bytes); return Preparation.UnixImage(s); }

    [Fact]
    public void ElfAndMachOApphostsAreRecognisedWithTheirArchitecture()
    {
        Assert.Equal(("ELF", (Architecture?)Architecture.X64), Read(Elf(3, 0x3E)));
        Assert.Equal(("ELF", (Architecture?)Architecture.Arm64), Read(Elf(2, 0xB7)));
        Assert.Equal(("Mach-O", (Architecture?)Architecture.X64), Read(MachO(0x01000007, 2)));
        Assert.Equal(("Mach-O", (Architecture?)Architecture.Arm64), Read(MachO(0x0100000C, 2)));
    }

    [Fact]
    public void OtherFilesAreNotNativeApphosts()
    {
        Assert.Null(Read("#!/bin/sh\nexec ./app \"$@\"\n"u8.ToArray()));
        Assert.Null(Read([(byte)'M', (byte)'Z', 0x90, 0, 3, 0, 0, 0, 4, 0, 0, 0, 0xFF, 0xFF, 0, 0, 0xB8, 0, 0, 0, 0, 0]));
        Assert.Null(Read(Elf(1, 0x3E)));            // relocatable object, not an executable
        Assert.Null(Read(Elf(3, 0x3E, cls: 1)));    // 32-bit
        Assert.Null(Read(MachO(0x0100000C, 6)));    // dylib
        Assert.Null(Read([0x7F, (byte)'E', (byte)'L']));
    }

    [Fact]
    public void ManagedAssemblyOfAnApphostKeepsDottedNames()
    {
        string dir = Path.Combine(Path.GetTempPath(), "app");
        Assert.Equal(Path.Combine(dir, "Contoso.App.dll"), TargetDiagnostics.ManagedAssemblyPath(Path.Combine(dir, "Contoso.App.exe")));
        Assert.Equal(Path.Combine(dir, "Contoso.App.dll"), TargetDiagnostics.ManagedAssemblyPath(Path.Combine(dir, "Contoso.App")));
        Assert.Equal(Path.Combine(dir, "SemanticTarget.dll"), TargetDiagnostics.ManagedAssemblyPath(Path.Combine(dir, "SemanticTarget")));
        Assert.Equal(Path.Combine(dir, "Tool.dll"), TargetDiagnostics.ManagedAssemblyPath(Path.Combine(dir, "Tool.dll")));
    }

    [Fact]
    public void ApphostWithoutExtensionBesideItsAssemblyIsInspectedAsAnApplication()
    {
        string sample = Path.Combine(AppContext.BaseDirectory, "SampleTarget");
        Assert.True(File.Exists(Path.Combine(sample, "TSharpWorkbench.SampleTarget.dll")), "SampleTarget is built with the tests.");
        string root = Path.Combine(Path.GetTempPath(), "tsw-apphost-" + Guid.NewGuid().ToString("N")[..12]);
        try
        {
            Directory.CreateDirectory(root);
            foreach (string file in Directory.GetFiles(sample)) File.Copy(file, Path.Combine(root, Path.GetFileName(file)));
            string native = Path.Combine(root, "TSharpWorkbench.SampleTarget");
            File.WriteAllBytes(native, Elf(3, RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? (ushort)0xB7 : (ushort)0x3E));
            var inspection = TargetDiagnostics.Inspect(native);
            Assert.True(inspection.Portable, "a native apphost is an executable");
            Assert.True(inspection.AppHost);
            Assert.Equal("TSharpWorkbench.SampleTarget", inspection.Main?.Name);
            Assert.NotNull(inspection.Framework);
            Assert.Equal(RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? Architecture.Arm64 : Architecture.X64, Preparation.ImageArchitecture(native));

            // A script with the same name is still refused: only real executable images are accepted.
            File.WriteAllText(native, "#!/bin/sh\n");
            Assert.False(TargetDiagnostics.Inspect(native).Portable);
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
