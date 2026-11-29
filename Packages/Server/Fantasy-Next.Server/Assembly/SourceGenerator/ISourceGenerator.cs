namespace Fantasy.Assembly;

public interface ISourceGenerator
{
    string SourceGeneratorName { get; }
    
    /// <summary>
    /// 获取适用于指定 Scene 的注册项下标。
    /// </summary>
    int[] GetSceneIndices(string scene);
}