using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

[assembly: InternalsVisibleTo("Fantasy-Next.Unity.Entitas.Editor")]

namespace Fantasy
{
    /// <summary>
    /// 驱动全部 Scene 的 Update、LateUpdate 和 FixedUpdate。第一次创建 Scene 时自动生成，不需要手动放到场景里。
    /// </summary>
    public sealed class EntitasRuntime : MonoBehaviour
    {
        public const string VERSION = "Fantasy.Next.Unity.Entitas 1.0.0";

        private static EntitasRuntime _instance;
        // 面板（Editor 程序集）也读它。遍历期间被销毁的 Scene 位置是 null。
        internal static readonly List<Scene> Scenes = new List<Scene>();
        
        private static bool _running;
        private static bool _hasRemoved;

        internal static void Add(Scene scene)
        {
            Scenes.Add(scene);

            // 编辑器模式下不能 DontDestroyOnLoad，也没有 Update 回调：由调用方自己调 Scene.Update() / LateUpdate() / FixedUpdate()。
            if (_instance == null && Application.isPlaying)
            {
                _instance = new GameObject("[Fantasy.Entitas]").AddComponent<EntitasRuntime>();
            }
        }

        internal static void Remove(Scene scene)
        {
            if (!_running)
            {
                Scenes.Remove(scene);
                return;
            }

            var index = Scenes.IndexOf(scene);

            if (index >= 0)
            {
                Scenes[index] = null;
                _hasRemoved = true;
            }
        }

        private void Awake()
        {
            DontDestroyOnLoad(this);
        }

        private void Update() => Run(static scene => scene.Update());

        private void LateUpdate() => Run(static scene => scene.LateUpdate());

        private void FixedUpdate() => Run(static scene => scene.FixedUpdate());

        private static void Run(Action<Scene> update)
        {
            // 系统里可以创建、销毁 Scene：新建的排在后面，下一次才开始执行；销毁的位置被置空，这里跳过。
            var count = Scenes.Count;
            _running = true;

            try
            {
                for (var index = 0; index < count; index++)
                {
                    var scene = Scenes[index];

                    if (scene != null)
                    {
                        update(scene);
                    }
                }
            }
            finally
            {
                _running = false;

                if (_hasRemoved)
                {
                    _hasRemoved = false;
                    Scenes.RemoveAll(static scene => scene == null);
                }
            }
        }

        private void OnDestroy()
        {
            // 退出运行或者被手动销毁：没有东西再驱动 Update 了，把 Scene 都销毁掉。
            // 不这样做的话，关闭 Domain Reload 时这些 Scene 会留到下一次运行。
            foreach (var scene in Scenes.ToArray())
            {
                scene?.Dispose();
            }

            Scenes.Clear();
            _instance = null;
        }
    }
}
