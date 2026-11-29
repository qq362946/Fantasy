namespace Fantasy.SourceGenerator.Common;

internal sealed class SceneGroups
{
    private readonly List<int> _commonIndices = new();
    private readonly Dictionary<string, List<int>> _sceneIndices = new();

    public void Add(string scene, int index)
    {
        if (scene == null)
        {
            _commonIndices.Add(index);
            return;
        }

        if (!_sceneIndices.TryGetValue(scene, out var indices))
        {
            indices = new List<int>();
            _sceneIndices.Add(scene, indices);
        }
        indices.Add(index);
    }

    public static void WriteMembers(SourceCodeBuilder builder)
    {
        builder.AppendLine("private readonly global::System.Collections.Generic.Dictionary<string, int[]> _scenes = new global::System.Collections.Generic.Dictionary<string, int[]>();");
        builder.AppendLine();
        builder.AddXmlComment("GetSceneIndices");
        builder.AppendLine("public int[] GetSceneIndices(string scene) => scene != null && _scenes.TryGetValue(scene, out var indices) ? indices : global::System.Array.Empty<int>();");
    }

    public void WriteInitialization(SourceCodeBuilder builder)
    {
        foreach (var group in _sceneIndices)
        {
            // 合并公共协议和场景协议，保留它们在注册数组中的顺序。
            var indices = _commonIndices.Concat(group.Value).OrderBy(index => index);
            var sceneLiteral = Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(group.Key, quote: true);
            builder.AppendLine($"_scenes[{sceneLiteral}] = new int[] {{ {string.Join(", ", indices)} }};");
        }
    }
}