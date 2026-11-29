using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using Fantasy.Network;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static Fantasy.Tests.TestHelpers;

namespace Fantasy.Tests
{
    /// <summary>
    /// Unity 运行时相关的测试，不需要服务器：
    /// FantasyRuntime 的创建和销毁、主线程模型（await 之后回到主线程、回调在下一帧执行）、只能在主线程调用的检查。
    /// </summary>
    public class RuntimeTests
    {
        private const string RuntimeName = "[Fantasy]";

        [TearDown]
        public void TearDown()
        {
            Client.Close();
        }

        [UnityTest]
        public IEnumerator Start_CreatesRuntime_InDontDestroyOnLoad_AndCloseRemovesIt()
        {
            Client.Start();
            var go = GameObject.Find(RuntimeName);

            Assert.IsNotNull(go, "Client.Start 应创建 [Fantasy]");
            Assert.IsNotNull(go.GetComponent<FantasyRuntime>());
            Assert.AreEqual("DontDestroyOnLoad", go.scene.name, "切换场景时不能被销毁");

            Client.Close();
            yield return null;

            Assert.IsTrue(go == null, "Client.Close 应销毁 [Fantasy]");
        }

        [UnityTest]
        public IEnumerator CloseAndStartInSameFrame_LeavesOneWorkingRuntime()
        {
            Client.Start();
            Client.Close();
            Client.Start();

            // 旧的 [Fantasy] 在这一帧末尾才销毁，它的 OnDestroy 不能把新的客户端关掉。
            yield return null;

            Assert.AreEqual(1, UnityEngine.Object.FindObjectsOfType<FantasyRuntime>().Length);
            yield return Wait(Task.Delay(10));
        }

        [UnityTest]
        public IEnumerator DestroyingRuntimeObject_ClosesClient()
        {
            Client.Start();
            UnityEngine.Object.Destroy(GameObject.Find(RuntimeName));
            yield return null;

            // 客户端已经关闭，所以可以再次 Start；还在运行的话 Start 会抛异常。
            Assert.DoesNotThrow(() => Client.Start());
        }

        [Test]
        public void Start_InstallsFantasyContext_AndCloseRestoresUnityContext()
        {
            var unityContext = SynchronizationContext.Current;

            Client.Start();
            Assert.IsInstanceOf<Fantasy.SynchronizationContext>(SynchronizationContext.Current);

            Client.Close();
            Assert.AreSame(unityContext, SynchronizationContext.Current, "关闭后应还原 Unity 自己的 SynchronizationContext");
        }

        [UnityTest]
        public IEnumerator AwaitResumesOnMainThread()
        {
            Client.Start();
            var mainThread = Environment.CurrentManagedThreadId;

            async Task<int[]> Probe()
            {
                await Task.Delay(30);
                var afterDelay = Environment.CurrentManagedThreadId;
                await Task.Run(() => Thread.Sleep(10));
                return new[] { afterDelay, Environment.CurrentManagedThreadId };
            }

            var probe = Probe();
            yield return Wait(probe);

            Assert.AreEqual(mainThread, probe.Result[0], "Task.Delay 之后应回到主线程");
            Assert.AreEqual(mainThread, probe.Result[1], "Task.Run 之后应回到主线程");
        }

        [UnityTest]
        public IEnumerator PostedCallback_RunsInALaterFrame()
        {
            Client.Start();
            var postedFrame = Time.frameCount;
            var ranFrame = -1;

            SynchronizationContext.Current.Post(_ => ranFrame = Time.frameCount, null);
            Assert.AreEqual(-1, ranFrame, "Post 不应立即执行");

            yield return null;
            yield return null;

            Assert.Greater(ranFrame, postedFrame, "回调应在之后某一帧的 FantasyRuntime.Update 里执行");
        }

        [UnityTest]
        public IEnumerator FantasyApi_OffMainThread_Throws()
        {
            Client.Start();
            var connect = Task.Run(() => Session.Connect(Examples.DefaultAddress, NetworkProtocolType.TCP));

            Exception error = null;
            yield return WaitFailure(connect, e => error = e);

            Assert.IsInstanceOf<InvalidOperationException>(error, "在后台线程调用 Fantasy 应直接报错，而不是悄悄出问题");
        }

        [UnityTest]
        public IEnumerator ConnectRefused_FailsFast_OnMainThread()
        {
            Client.Start();
            var mainThread = Environment.CurrentManagedThreadId;
            var failedOn = -1;

            async Task ConnectNowhere()
            {
                try
                {
                    await Session.Connect("127.0.0.1:1", NetworkProtocolType.TCP);
                }
                finally
                {
                    failedOn = Environment.CurrentManagedThreadId;
                }
            }

            // 连接被拒绝时 Fantasy 会输出一条错误日志，这是预期的。
            LogAssert.ignoreFailingMessages = true;
            yield return WaitFailure(ConnectNowhere(), _ => { }, 5);
            LogAssert.ignoreFailingMessages = false;

            Assert.AreEqual(mainThread, failedOn, "失败也应在主线程上返回");
        }
    }
}
