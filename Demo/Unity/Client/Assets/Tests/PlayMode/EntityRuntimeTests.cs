using System.Collections;
using Fantasy.Entitas;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Fantasy.Tests
{
    /// <summary>
    /// 实体系统在运行时的行为，不需要服务器：
    /// 系统自动注册（不用手写初始化）、[Fantasy.Entitas] 物体的创建、Update / LateUpdate / FixedUpdate 由它每帧驱动。
    /// 用法本身见 Assets/Scripts/EntityExamples.cs。
    /// </summary>
    public class EntityRuntimeTests
    {
        private const string RuntimeName = "[Fantasy.Entitas]";

        private Scene _scene;

        [TearDown]
        public void TearDown()
        {
            _scene?.Dispose();
        }

        [Test]
        public void Systems_AreRegisteredAutomatically()
        {
            // 这里没有调用任何注册方法：进入播放模式时，生成的 Fantasy_Next_Demo_EntitySystemRegistrar 已经自动登记。
            _scene = Scene.Create();
            var hero = Entity.Create<Hero>(_scene);

            Assert.AreEqual("无名", hero.Name, "HeroAwakeSystem 应当已经执行");
        }

        [Test]
        public void CreatingAScene_CreatesRuntime_InDontDestroyOnLoad()
        {
            _scene = Scene.Create();
            var go = GameObject.Find(RuntimeName);

            Assert.IsNotNull(go, "第一次创建 Scene 时应创建 [Fantasy.Entitas]");
            Assert.IsNotNull(go.GetComponent<EntitasRuntime>());
            Assert.AreEqual("DontDestroyOnLoad", go.scene.name, "切换场景时不能被销毁");
        }

        [UnityTest]
        public IEnumerator Runtime_DrivesUpdateSystems_EveryFrame()
        {
            _scene = Scene.Create();
            // isPool: false：销毁之后还要读它的字段。
            var move = Entity.Create<Hero>(_scene).AddComponent<MoveComponent>(false);
            move.Velocity = 1;

            // 没有手动调用 scene.Update()：等几帧，位置自己在变。
            yield return null;
            yield return null;
            yield return null;

            Assert.Greater(move.Position, 0f, "UpdateSystem 应当每帧执行");
            Assert.Greater(move.SyncedPosition, 0f, "LateUpdateSystem 应当每帧执行");

            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            Assert.Greater(move.FixedSteps, 0, "FixedUpdateSystem 应当按固定步长执行");
        }

        [UnityTest]
        public IEnumerator DisposedScene_IsNoLongerDriven()
        {
            _scene = Scene.Create();
            var move = Entity.Create<Hero>(_scene).AddComponent<MoveComponent>(false);
            move.Velocity = 1;
            yield return null;

            _scene.Dispose();
            yield return null;
            yield return new WaitForFixedUpdate();

            Assert.IsTrue(move.IsDisposed, "Scene 销毁时它下面的实体一起销毁");
            // MoveComponentDestroySystem 把字段清成了 0；销毁后如果还在被驱动，这里会大于 0。
            Assert.AreEqual(0, move.FixedSteps, "销毁后的 Scene 不应当再被驱动");
        }
    }
}
