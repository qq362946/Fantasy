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

        // 一条协议可以属于多个 Scene，用逗号分隔（如 "Gate,Map"）：RPC 的发起方和处理方都要注册请求和响应。
        foreach (var name in scene.Split(','))
        {
            var key = name.Trim();
            if (!_sceneIndices.TryGetValue(key, out var indices))
            {
                indices = new List<int>();
                _sceneIndices.Add(key, indices);
            }
            if (!indices.Contains(index))
            {
                indices.Add(index);
            }
        }
    }

    public void WriteProtocolMembers(SourceCodeBuilder builder, string fieldName = "_scenes", string methodName = "GetSceneIndices", string commonFieldName = "_commonIndices")
    {
        WriteField(builder, fieldName);
        // 没有公共协议时也生成（空数组），让未指定 Scene 的回退始终可见
        builder.AppendLine($"private readonly int[] {commonFieldName} = new int[] {{ {string.Join(", ", _commonIndices)} }};");
        builder.AppendLine();
        WriteMethod(builder, fieldName, methodName, commonFieldName);
    }

    public static void WriteField(SourceCodeBuilder builder, string fieldName = "_scenes")
    {
        builder.AppendLine($"private readonly global::System.Collections.Generic.Dictionary<string, int[]> {fieldName} = new global::System.Collections.Generic.Dictionary<string, int[]>();");
    }

    public static void WriteMethod(SourceCodeBuilder builder, string fieldName = "_scenes", string methodName = "GetSceneIndices", string fallback = "global::System.Array.Empty<int>()")
    {
        builder.AddXmlComment(methodName);
        builder.AppendLine($"public int[] {methodName}(string scene) => scene != null && {fieldName}.TryGetValue(scene, out var indices) ? indices : {fallback};");
    }

    public void WriteInitialization(SourceCodeBuilder builder, string fieldName = "_scenes")
    {
        foreach (var group in _sceneIndices)
        {
            // 合并公共协议和场景协议，保留它们在注册数组中的顺序。
            var indices = _commonIndices.Concat(group.Value).OrderBy(index => index);
            var sceneLiteral = Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(group.Key, quote: true);
            builder.AppendLine($"{fieldName}[{sceneLiteral}] = new int[] {{ {string.Join(", ", indices)} }};");
        }
    }
}