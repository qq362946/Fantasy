using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Fantasy.Assembly;
using UnityEngine;

namespace Fantasy
{
    /// <summary>
    /// Fantasy 的项目设置，保存在某个 Resources 文件夹里的 FantasySettings.asset（默认 Assets/Fantasy/Resources）。
    /// 在 Unity 菜单 Fantasy → 程序集注册 里编辑，不需要手动修改。
    /// </summary>
    public sealed class FantasySettings : ScriptableObject
    {
        public const string ResourcesPath = "FantasySettings";

        [Serializable]
        public sealed class AssemblyEntry
        {
            [Tooltip("程序集名称，例如 Fantasy.Demo。")]
            public string assemblyName;

            [Tooltip("源生成器为这个程序集生成的初始化类的完整类名。")]
            public string initializerType;
        }

        [Tooltip("Client.Start 时自动注册到框架的程序集。")]
        [SerializeField] private List<AssemblyEntry> assemblies = new List<AssemblyEntry>();

        /// <summary>
        /// Client.Start 时自动注册的程序集。
        /// </summary>
        public IReadOnlyList<AssemblyEntry> Assemblies => assemblies;

        internal List<AssemblyEntry> Entries => assemblies;

        /// <summary>
        /// 执行设置里每个程序集的 AssemblyInitializer，把它的协议和消息处理器注册到框架。由 Client.Start 调用。
        /// </summary>
        internal static Task InitializeAssemblies()
        {
            var settings = Resources.Load<FantasySettings>(ResourcesPath);

            if (settings == null)
            {
                return Task.CompletedTask;
            }

            var loadedAssemblies = AppDomain.CurrentDomain.GetAssemblies();
            var tasks = new List<Task>();

            foreach (var entry in settings.assemblies)
            {
                // Hot-update assemblies loaded from bytes already have an Assembly instance.
                var assembly = Array.Find(loadedAssemblies, candidate => candidate.GetName().Name == entry.assemblyName);
                var type = assembly != null
                    ? assembly.GetType(entry.initializerType)
                    : Type.GetType($"{entry.initializerType}, {entry.assemblyName}");

                if (type == null || !typeof(IAssemblyInitializer).IsAssignableFrom(type))
                {
                    // 程序集改名、删除，或者 IL2CPP 打包时被裁掉了（窗口会自动生成 link.xml 防止这种情况）。
                    tasks.Add(Task.FromException(new InvalidOperationException(
                        $"Fantasy：找不到程序集 {entry.assemblyName} 的初始化类 {entry.initializerType}，请在菜单 Fantasy → 程序集注册 里检查。")));
                    continue;
                }

                try
                {
                    tasks.Add(((IAssemblyInitializer)Activator.CreateInstance(type)).Initialize());
                }
                catch (Exception e)
                {
                    // 放进 Task 里，由 Session.Connect 抛出，而不是让 Client.Start 半途失败。
                    tasks.Add(Task.FromException(e));
                }
            }

            return Task.WhenAll(tasks);
        }
    }
}
