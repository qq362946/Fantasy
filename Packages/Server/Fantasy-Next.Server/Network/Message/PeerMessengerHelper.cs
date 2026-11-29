using System.Runtime.CompilerServices;
using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy;

/// <summary>
/// PeerMessenger 的 Scene 扩展方法。
/// </summary>
public static class PeerMessengerHelper
{
    /// <summary>
    /// 向指定 Peer 发送消息，不等待响应。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="peerId">目标 Peer 的 Id。</param>
    /// <param name="message">要发送的消息。</param>
    /// <typeparam name="T">消息类型。</typeparam>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FTask Send<T>(this Scene scene, UInt128 peerId, T message) where T : IPeerMessage
    {
        return scene.PeerMessenger.Send(peerId, message);
    }

    /// <summary>
    /// 向指定 Peer 发送请求，并等待响应。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="peerId">目标 Peer 的 Id。</param>
    /// <param name="message">要发送的请求。</param>
    /// <typeparam name="T">请求类型。</typeparam>
    /// <returns>对端返回的响应。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FTask<IPeerResponse> Call<T>(this Scene scene, UInt128 peerId, T message) where T : IPeerMessage
    {
        return scene.PeerMessenger.Call(peerId, message);
    }
}
