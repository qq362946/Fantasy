using System.Collections.Generic;
using System.Linq;
using Fantasy.Entitas;
using NUnit.Framework;

namespace Fantasy.Tests
{
    /// <summary>
    /// 实体系统的离线检查：逐个运行 EntityExamples 里的例子（Assets/Scripts/EntityExamples.cs），不需要服务器，也不用进入播放模式。
    /// 编辑器模式下没有 [Fantasy.Entitas] 物体驱动，例子里是自己调用 scene.Update() 等方法的。
    /// </summary>
    public class EntityExamplesTests
    {
        public static IEnumerable<string> ExampleNames => EntityExamples.All.Select((e, i) => $"{i + 1:00} {e.Name}");

        [SetUp]
        public void SetUp()
        {
            // 运行时生成的注册器会自动登记（RuntimeInitializeOnLoadMethod）；编辑器模式下不会触发，所以手动登记一次，重复登记没有影响。
            // 启动之后才加载的程序集（比如 HybridCLR 热更）也是这样手动调用。
            Fantasy.Generated.Fantasy_Next_Demo_EntitySystemRegistrar.Register();
            EntityExamples.Output = UnityEngine.Debug.Log;
        }

        [Test]
        public void Example([ValueSource(nameof(ExampleNames))] string name)
        {
            EntityExamples.Run(EntityExamples.All[int.Parse(name.Substring(0, 2)) - 1]);
        }

        /// <summary>
        /// 每个例子结束时都销毁了自己的 Scene：全部跑完以后不应当留下任何存活的实体。
        /// </summary>
        [Test]
        public void DisposingTheScene_LeavesNothingAlive()
        {
            var scene = Scene.Create();
            var hero = Entity.Create<Hero>(scene, false);
            var health = hero.AddComponent<HealthComponent>(false);

            scene.Dispose();

            Assert.IsTrue(scene.IsDisposed);
            Assert.IsTrue(hero.IsDisposed);
            Assert.IsTrue(health.IsDisposed);
        }
    }
}
