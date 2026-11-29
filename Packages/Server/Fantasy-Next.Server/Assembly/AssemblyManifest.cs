using System.Collections.Concurrent;
using Fantasy.Assembly;

namespace Fantasy;

/// <summary>
/// 程序集清单类
/// 封装程序集的元数据和各种系统注册器，用于统一管理程序集的生命周期和系统注册
/// </summary>
public sealed class AssemblyManifest
{
    /// <summary>
    /// 程序集唯一标识符
    /// 通过程序集名称的哈希值生成
    /// </summary>
    public long AssemblyManifestId { get; private set; }
    
    /// <summary>
    /// 程序集名称
    /// </summary>
    public string AssemblyName { get; private set; }

    /// <summary>
    /// 程序集实例
    /// </summary>
    public System.Reflection.Assembly Assembly { get; private set; }

    /// <summary>
    /// 生成器集合
    /// Key: 生成器名字, Value: 生成器实例
    /// </summary>
    private readonly ConcurrentDictionary<string, ISourceGenerator> _sourceGenerators = new ConcurrentDictionary<string, ISourceGenerator>();
    
    /// <summary>
    /// 程序集清单集合
    /// Key: 程序集唯一标识, Value: 程序集清单对象
    /// </summary>
    internal static readonly ConcurrentDictionary<long, AssemblyManifest> Manifests = new ConcurrentDictionary<long, AssemblyManifest>();

    private AssemblyManifest() { }

    private AssemblyManifest(IAssemblyInitializer assemblyInitializer)
    {
        AssemblyName = assemblyInitializer.AssemblyName;
        Assembly = assemblyInitializer.Assembly;
        AssemblyManifestId = assemblyInitializer.AssemblyManifestId;
        
        foreach (var sourceGenerator in assemblyInitializer.GetSourceGenerators())
        {
            _sourceGenerators[sourceGenerator.SourceGeneratorName] = sourceGenerator;
        }
    }
    
    public T GetSourceGenerator<T>(string sourceGeneratorName) where T : ISourceGenerator
    {
        if (_sourceGenerators.TryGetValue(sourceGeneratorName, out var sourceGenerator))
        {
            return (T)sourceGenerator;
        }
        
        throw new KeyNotFoundException($"Source generator '{sourceGeneratorName}' not found in assembly '{AssemblyName}'.");
    }

    /// <summary>
    /// 获取当前程序集里标记了 <see cref="CollectibleAttribute"/>，并且继承或实现了 <typeparamref name="TBase"/> 的全部类型，不区分 Scene。
    /// </summary>
    public IEnumerable<Type> GetCollectedTypes<TBase>()
    {
        return Collected(typeof(TBase), null, true).Select(static item => item.Type);
    }

    /// <summary>
    /// 为 <see cref="GetCollectedTypes{TBase}()"/> 返回的每个类型创建一个实例。
    /// </summary>
    /// <exception cref="InvalidOperationException">某个类型没有可访问的无参构造函数。</exception>
    public IEnumerable<TBase> CreateCollected<TBase>()
    {
        return Collected(typeof(TBase), null, true).Select(static item => (TBase)Create(item));
    }

    /// <summary>
    /// 获取当前程序集里标记了 <see cref="CollectibleAttribute"/>、适用于指定 Scene，并且继承或实现了 <typeparamref name="TBase"/> 的类型。
    /// </summary>
    /// <param name="scene">Scene 类型；返回未标注 Scene 的类型和标注了这个 Scene 的类型，为 null 时只返回未标注 Scene 的类型。</param>
    public IEnumerable<Type> GetCollectedTypes<TBase>(string scene)
    {
        return Collected(typeof(TBase), scene, false).Select(static item => item.Type);
    }

    /// <summary>
    /// 为 <see cref="GetCollectedTypes{TBase}(string)"/> 返回的每个类型创建一个实例。
    /// </summary>
    /// <exception cref="InvalidOperationException">某个类型没有可访问的无参构造函数。</exception>
    public IEnumerable<TBase> CreateCollected<TBase>(string scene)
    {
        return Collected(typeof(TBase), scene, false).Select(static item => (TBase)Create(item));
    }

    private static object Create((Type Type, Func<object> Factory) item)
    {
        return item.Factory != null
            ? item.Factory()
            : throw new InvalidOperationException($"Type '{item.Type}' has no accessible parameterless constructor.");
    }

    private IEnumerable<(Type Type, Func<object> Factory)> Collected(Type baseType, string scene, bool allScenes)
    {
        if (!_sourceGenerators.TryGetValue("CollectibleRegistrar", out var sourceGenerator))
        {
            yield break;
        }

        var registrar = (ICollectibleRegistrar)sourceGenerator;
        var typeHandles = registrar.TypeHandles();
        var factories = registrar.Factories();

        // 生成器已经按"基类 + Scene"建好索引，这里只是一次字典查找。
        foreach (var index in allScenes ? registrar.GetIndices(baseType.TypeHandle) : registrar.GetIndices(baseType.TypeHandle, scene))
        {
            yield return (Type.GetTypeFromHandle(typeHandles[index]), factories[index]);
        }
    }

    /// <summary>
    /// 注册程序集清单
    /// </summary>
    /// <param name="assemblyInitializer"></param>
    /// <exception cref="ArgumentNullException"></exception>
    public static async Task Register(IAssemblyInitializer assemblyInitializer)
    {
        if (assemblyInitializer == null)
        {
            throw new ArgumentNullException(nameof(assemblyInitializer));
        }

        var manifest = new AssemblyManifest(assemblyInitializer);
        Manifests[assemblyInitializer.AssemblyManifestId] = manifest;
        await AssemblyLifecycle.OnLoad(manifest);
    }

    /// <summary>
    /// 取消注册指定程序集的清单
    /// </summary>
    /// <param name="assemblyManifestId">程序集唯一标识</param>
    /// <param name="assembly">可选的程序集实例。指定时仅注销属于该程序集实例的清单</param>
    public static async Task Unregister(long assemblyManifestId, System.Reflection.Assembly assembly = null)
    {
        if (!Manifests.TryGetValue(assemblyManifestId, out var manifest) ||
            (assembly != null && !ReferenceEquals(manifest.Assembly, assembly)))
        {
            // 指定了程序集实例：清单已经注销或被新版本替换，这个实例已经没有要注销的了。
            if (assembly != null)
            {
                return;
            }

            throw new KeyNotFoundException($"Assembly manifest '{assemblyManifestId}' not found.");
        }

        await AssemblyLifecycle.OnUnLoad(manifest);
        // 只删除这一个清单：OnUnLoad 期间可能已经注册了新版本，不能把它删掉。
        Manifests.TryRemove(new KeyValuePair<long, AssemblyManifest>(assemblyManifestId, manifest));
    }
}
