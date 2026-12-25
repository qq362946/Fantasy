using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Fantasy.Stream;
// ReSharper disable InconsistentNaming

namespace Fantasy.Helper;

public static class SocketHelper
{
    /// <summary>
    /// TCP 两端共用的发送循环。current 非空时从上次异步完成继续，返回 true 表示仍有发送在途。
    /// 偏移量是连接自己的状态，不能移动共享流的游标。
    /// </summary>
    internal static bool FlushSendQueue(Socket socket, SocketAsyncEventArgs args, Queue<NetworkPackStream> queue,
        ref NetworkPackStream current, IDisposable channel)
    {
        try
        {
            while (true)
            {
                if (current == null)
                {
                    if (!queue.TryDequeue(out current))
                    {
                        return false;
                    }

                    var bytes = current.SendBuffer;
                    args.SetBuffer(bytes.Array, bytes.Offset, bytes.Count);
                    if (socket.SendAsync(args))
                    {
                        return true;
                    }
                }

                // 同步完成的部分发送保留原来的循环上限。异步完成后从这里继续。
                for (var i = 0; i < 10000; ++i)
                {
                    var sent = args.BytesTransferred;
                    if (args.SocketError != SocketError.Success || sent == 0)
                    {
                        break;
                    }
                    if (sent >= args.Count)
                    {
                        current.Return();
                        current = null;
                        break;
                    }

                    args.SetBuffer(args.Offset + sent, args.Count - sent);
                    if (socket.SendAsync(args))
                    {
                        return true;
                    }
                }

                if (current != null)
                {
                    current.Return();
                    current = null;
                    channel.Dispose();
                    return false;
                }
            }
        }
        catch
        {
            // SendAsync 同步抛错时没有完成回调。当前包已出队，不能依赖清理队列来归还。
            current?.Return();
            current = null;
            channel.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 针对 Windows 平台设置UDP连接重置选项。
    /// </summary>
    /// <param name="socket">要设置选项的 <see cref="Socket"/> 实例。</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetSioUdpConnReset(this Socket socket)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return;
        }

        /*
        目前这个问题只有Windows下才会出现。
        服务器端在发送数据时捕获到了一个异常，
        这个异常导致原因应该是远程客户端的UDP监听已停止导致数据发送出错。
        按理说UDP是无连接的，报这个异常是不合理的
        这个异常让整UDP的服务监听也停止了。
        这样就因为一个客户端的数据发送无法到达而导致了服务挂了，所有客户端都无法与服务器通信了
        想详细了解看下https://blog.csdn.net/sunzhen6251/article/details/124168805*/
        const uint IOC_IN = 0x80000000;
        const uint IOC_VENDOR = 0x18000000;
        const int SIO_UDP_CONNRESET = unchecked((int)(IOC_IN | IOC_VENDOR | 12));

        socket.IOControl(SIO_UDP_CONNRESET, new[] { Convert.ToByte(false) }, null);
    }

    /// <summary>
    /// 将 Socket 缓冲区大小设置为操作系统限制。
    /// </summary>
    /// <param name="socket">要设置缓冲区大小的 Socket。</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetSocketBufferToOsLimit(this Socket socket)
    {
        socket.SetReceiveBufferToOSLimit();
        socket.SetSendBufferToOSLimit();
    }

    /// <summary>
    /// 将 Socket 接收缓冲区大小设置为操作系统限制。
    /// 最多比当前值增加 stepSize * attempts 字节（默认约 100 MB）。
    /// </summary>
    /// <param name="socket">要设置接收缓冲区大小的 Socket。</param>
    /// <param name="stepSize">结果的精度：最终值与系统上限的差距不超过这个步长。</param>
    /// <param name="attempts">与 stepSize 相乘得到最多增加多少字节。</param>
    public static void SetReceiveBufferToOSLimit(this Socket socket, int stepSize = 1024, int attempts = 100_000)
    {
        GrowBufferToLimit(socket, true, stepSize, attempts);
    }

    /// <summary>
    /// 将 Socket 发送缓冲区大小设置为操作系统限制。
    /// 最多比当前值增加 stepSize * attempts 字节（默认约 100 MB）。
    /// </summary>
    /// <param name="socket">要设置发送缓冲区大小的 Socket。</param>
    /// <param name="stepSize">结果的精度：最终值与系统上限的差距不超过这个步长。</param>
    /// <param name="attempts">与 stepSize 相乘得到最多增加多少字节。</param>
    public static void SetSendBufferToOSLimit(this Socket socket, int stepSize = 1024, int attempts = 100_000)
    {
        GrowBufferToLimit(socket, false, stepSize, attempts);
    }

    /// <summary>
    /// 把缓冲区尽量调大到系统允许的上限。
    /// </summary>
    private static void GrowBufferToLimit(Socket socket, bool receive, int stepSize, int attempts)
    {
        if (stepSize <= 0 || attempts <= 0)
        {
            return;
        }

        var good = GetBufferSize(socket, receive);
        var limit = (int)Math.Min(int.MaxValue, good + (long)stepSize * attempts);
        var rejected = 0;
        long step = stepSize;

        // 阶段一：步长翻倍向上试。
        while (good < limit)
        {
            var target = (int)Math.Min(limit, good + step);

            if (!TrySetBufferSize(socket, receive, target, out var actual))
            {
                rejected = target;
                break;
            }

            if (actual <= good)
            {
                // 系统没有报错但也没有再增长：已经到上限了。
                return;
            }

            good = actual;
            step *= 2;
        }

        // 阶段二：上限落在 (good, rejected) 之间，二分到 stepSize 的精度。
        while (rejected - good > stepSize)
        {
            var middle = good + (rejected - good) / 2;

            if (TrySetBufferSize(socket, receive, middle, out var actual) && actual > good)
            {
                good = Math.Min(actual, rejected - 1);
            }
            else
            {
                rejected = middle;
            }
        }
    }

    private static int GetBufferSize(Socket socket, bool receive)
    {
        return receive ? socket.ReceiveBufferSize : socket.SendBufferSize;
    }

    private static bool TrySetBufferSize(Socket socket, bool receive, int size, out int actual)
    {
        try
        {
            if (receive)
            {
                socket.ReceiveBufferSize = size;
            }
            else
            {
                socket.SendBufferSize = size;
            }

            actual = GetBufferSize(socket, receive);
            return true;
        }
        catch (SocketException)
        {
            actual = 0;
            return false;
        }
    }
}
