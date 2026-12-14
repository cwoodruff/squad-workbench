using System.Security.Cryptography;
using System.Text;
using Workbench.Core.Runtime.Copilot;

namespace Workbench.Copilot.Tests;

/// <summary>A temporary runtime folder, with a manifest that matches it until a test changes one of them.</summary>
internal sealed class RuntimeFolderFixture : IDisposable
{
    public const string Rid = "test-rid";

    public RuntimeFolderFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "wb-copilot-" + Guid.NewGuid().ToString("N"));
        BaseDirectory = Root;
        Folder = Path.Combine(Root, "runtimes", Rid, "native");
        Directory.CreateDirectory(Folder);

        Add("copilot-runtime", "binary");
        Add("runtime.node", "node");
        Add("copilot-sdk/index.js", "js");
        Add(".copilot-runtime-assets", "b\na\n");
    }

    public string Root { get; }

    public string BaseDirectory { get; }

    public string Folder { get; }

    public List<(string Algorithm, string Hex, string Path)> Lines { get; } = [];

    public void Add(string relative, string content)
    {
        var path = Path.Combine(Folder, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        var bytes = Encoding.UTF8.GetBytes(content);
        var algorithm = relative == ".copilot-runtime-assets" ? RuntimeManifest.Sha256SortedLines : RuntimeManifest.Sha256;
        Lines.Add((algorithm, algorithm == RuntimeManifest.Sha256 ? Convert.ToHexStringLower(SHA256.HashData(bytes)) : RuntimeManifest.Hash(algorithm, bytes), relative));
    }

    public RuntimeManifest Manifest() =>
        RuntimeManifest.Parse(Rid, string.Join('\n', Lines.Select(l => $"{l.Algorithm} {l.Hex} {l.Path}")));

    public RuntimeLaunchCheck Check(string? rid = Rid, Func<string, RuntimeManifest?>? manifests = null)
    {
        var manifest = Manifest();
        return new RuntimeLaunchCheck(BaseDirectory, rid, manifests ?? (r => r == Rid ? manifest : null));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, true);
        }
        catch (IOException)
        {
        }
    }
}
