using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using Fantasy.Collections;
using Fantasy.Collections.Pooled;
// ReSharper disable InconsistentNaming
#pragma warning disable CS8632 // The annotation for nullable reference types should only be used in code within a '#nullable' annotations context.

namespace Fantasy.Helper
{

    /// <summary>
    /// 提供 IP 端点的解析、复制和比较功能，支持 IPv4、IPv6 和需要 DNS 解析的主机名。
    /// </summary>
    /// <remarks>
    /// 端点字符串由本类拆分主机和端口，IP 地址本身交给 <see cref="IPAddress.TryParse(string, out IPAddress)"/> 解析。
    /// 这样无需依赖 Unity 标准 API 配置中不可用的 IPEndPoint.Parse / TryParse。
    /// </remarks>
    public static class IPEndPointHelper
    {
        /// <summary>
        /// 将包含主机和端口的字符串解析为一个 IP 端点。
        /// </summary>
        /// <param name="address">
        /// 必须包含端口，范围为 0 到 65535。例如：192.168.1.1:8080、[::1]:8080 或 game.example.com:8080。
        /// IPv6 端点应使用方括号包住地址，以明确区分地址中的冒号和端口分隔符。
        /// </param>
        /// <param name="requireLocalAddress">
        /// 是否要求主机名经 DNS 解析后选出的地址属于本机。
        /// <para>
        /// <see langword="true"/>：用于服务端绑定。只从 DNS 结果中选择本机网卡的单播地址，
        /// 或 IPv4 / IPv6 回环地址（127.0.0.1 / ::1）；没有匹配项时抛出异常。
        /// 这里的“本机”指当前机器，并非任意内网地址，也不会自动将远程地址改成本机地址。
        /// </para>
        /// <para>
        /// <see langword="false"/>：用于连接远程服务。不按本机网卡筛选 DNS 结果，允许选择远程地址。
        /// </para>
        /// <para>
        /// 此参数只影响主机名的 DNS 结果：直接传入 IPv4 / IPv6 字面地址时会原样使用，
        /// 不检查它是否属于本机，0.0.0.0 和 :: 这样的通配绑定地址也会保留。
        /// 因此，即使设为 true，解析成功也不保证后续 Socket.Bind 成功。
        /// </para>
        /// </param>
        /// <returns>使用指定端口和选出的 IP 地址创建的端点。符合条件的 DNS 结果中优先选择 IPv4，否则选择 IPv6。</returns>
        /// <exception cref="FormatException">
        /// 地址为空、主机或端口格式无效、DNS 解析或本机网卡查询失败，或主机名没有符合筛选条件的地址。
        /// </exception>
        /// <remarks>
        /// DNS 和本机网卡查询均同步执行。本方法只解析并选择一个地址，不创建 Socket，也不检测目标是否可连接。
        /// </remarks>
        /// <example>
        /// <code>
        /// // 连接远程服务：域名可以解析为其他机器的地址。
        /// var remote = IPEndPointHelper.Parse("game.example.com:8080", requireLocalAddress: false);
        /// // 绑定服务端：localhost 的解析结果必须匹配本机地址或回环地址。
        /// var local = IPEndPointHelper.Parse("localhost:8080", requireLocalAddress: true);
        /// // IP 字面地址直接使用；此处表示绑定所有 IPv6 本地接口。
        /// var any = IPEndPointHelper.Parse("[::]:8080", requireLocalAddress: true);
        /// </code>
        /// </example>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static IPEndPoint Parse(string address, bool requireLocalAddress)
        {
            if (string.IsNullOrEmpty(address))
            {
                throw new FormatException("address cannot be null or empty");
            }
        
            var span = address.AsSpan();

            try
            {
                ReadOnlySpan<char> ipSpan;
                ReadOnlySpan<char> portSpan;
            
                // [IPv6]:port：先定位右方括号，地址内部的冒号不参与端口分隔。
                if (span[0] == '[')
                {
                    var endBracketIndex = span.IndexOf(']');
                    if (endBracketIndex == -1)
                    {
                        throw new FormatException("Invalid IPv6 format: missing closing bracket");
                    }

                    ipSpan = span.Slice(1, endBracketIndex - 1);

                    if (endBracketIndex + 1 >= span.Length || span[endBracketIndex + 1] != ':')
                    {
                        throw new FormatException("Invalid format: expected ':' after IPv6 address");
                    }

                    portSpan = span.Slice(endBracketIndex + 2);
                }
                else
                {
                    // 未带方括号时，始终把最后一个冒号当作端口分隔符；不会推断省略的端口。
                    var lastColonIndex = span.LastIndexOf(':');
                    if (lastColonIndex == -1)
                    {
                        throw new FormatException("Invalid format: missing port separator ':'");
                    }

                    ipSpan = span.Slice(0, lastColonIndex);
                    portSpan = span.Slice(lastColonIndex + 1);
                }

                // 显式校验端口；允许 0，绑定时可由操作系统分配可用端口。
                if (!int.TryParse(portSpan, out var port) || port < 0 || port > 65535)
                {
                    throw new FormatException("Invalid port number");
                }
            
                return new IPEndPoint(ResolveHostAddress(ipSpan, requireLocalAddress), port);
            }
            catch (Exception e)
            {
                // 将格式、DNS 和地址筛选等错误统一为端点解析错误，并在消息中保留原始原因。
                throw new FormatException($"Error parsing Host and Port: '{address}'. " +
                                          $"Expected format: 'Host:Port' (e.g., 'game.example.com:8080', '192.168.1.1:8080' or '[::1]:8080'). " +
                                          $"Error: {e.Message}");
            }
        }
    
        /// <summary>
        /// 创建一个具有相同 IP 地址和端口的新端点对象。
        /// </summary>
        /// <param name="endPoint">要复制的端点，必须是非 null 的 <see cref="IPEndPoint"/>。</param>
        /// <returns>新的 <see cref="IPEndPoint"/> 实例；其 Address 仍引用原来的 <see cref="IPAddress"/>，不进行深拷贝。</returns>
        /// <exception cref="InvalidCastException">端点不是 <see cref="IPEndPoint"/>。</exception>
        /// <exception cref="NullReferenceException">端点为 null。</exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static IPEndPoint Clone(this EndPoint endPoint)
        {
            var ip = (IPEndPoint)endPoint;
            return new IPEndPoint(ip.Address, ip.Port);
        }
    
        /// <summary>
        /// 将通用端点视为 IP 端点，按 IP 地址和端口比较是否相等。
        /// </summary>
        /// <param name="endPoint">待比较的端点，必须是非 null 的 <see cref="IPEndPoint"/>。</param>
        /// <param name="ipEndPoint">另一个非 null 的 IP 端点。</param>
        /// <returns>地址按 <see cref="IPAddress.Equals(object)"/> 相等且端口相同时返回 true，否则返回 false。</returns>
        /// <exception cref="InvalidCastException">endPoint 不是 <see cref="IPEndPoint"/>。</exception>
        /// <exception cref="NullReferenceException">任一端点为 null。</exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IPEndPointEquals(this EndPoint endPoint, IPEndPoint ipEndPoint)
        {
            var ip = (IPEndPoint)endPoint;
            return ip.Address.Equals(ipEndPoint.Address) && ip.Port == ipEndPoint.Port;
        }
    
        /// <summary>
        /// 按 IP 地址和端口比较两个 IP 端点是否相等，不要求它们是同一个对象。
        /// </summary>
        /// <param name="endPoint">待比较的非 null IP 端点。</param>
        /// <param name="ipEndPoint">另一个非 null 的 IP 端点。</param>
        /// <returns>地址按 <see cref="IPAddress.Equals(object)"/> 相等且端口相同时返回 true，否则返回 false。</returns>
        /// <exception cref="NullReferenceException">任一端点为 null。</exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IPEndPointEquals(this IPEndPoint endPoint, IPEndPoint ipEndPoint)
        {
            return endPoint.Address.Equals(ipEndPoint.Address) && endPoint.Port == ipEndPoint.Port;
        }

        /// <summary>
        /// 将 IP 字面地址直接解析，或通过 DNS 为主机名选择一个符合条件的 IP 地址。
        /// </summary>
        /// <param name="host">不含端口的 IP 地址或主机名；由 Parse 拆出的 IPv6 地址已去掉外层方括号。</param>
        /// <param name="requireLocalAddress">
        /// true 时，将 DNS 候选地址限制为本机网卡的单播地址及 127.0.0.1 / ::1；false 时不限制其是否属于本机。
        /// 直接传入 IP 字面地址时不执行此筛选；完整使用说明见 Parse 的同名参数。
        /// </param>
        /// <returns>直接解析出的 IP，或 DNS 结果中首个符合条件的 IPv4；没有合适的 IPv4 时返回首个符合条件的 IPv6。</returns>
        /// <exception cref="ArgumentException">主机为空、仅包含空白，或主机名不符合 DNS API 的参数要求。</exception>
        /// <exception cref="SocketException">DNS 查询失败，或未启用本机筛选时没有可用的 IPv4 / IPv6 地址。</exception>
        /// <exception cref="InvalidOperationException">启用本机筛选后，DNS 结果中没有符合条件的本机地址。</exception>
        /// <exception cref="NetworkInformationException">读取本机网络接口信息失败。</exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static IPAddress ResolveHostAddress(ReadOnlySpan<char> host, bool requireLocalAddress)
        {
            if (host.IsEmpty)
            {
                throw new ArgumentException("Host cannot be empty.", nameof(host));
            }
        
            // IP 字面地址不走 DNS，也不受 requireLocalAddress 筛选，包括通配绑定地址。
            if (IPAddress.TryParse(host, out var ipAddress))
            {
                return ipAddress;
            }
        
            var hostName = host.ToString();
        
            if (string.IsNullOrWhiteSpace(hostName))
            {
                throw new ArgumentException("Host cannot be whitespace.", nameof(hostName));
            }
        
            // 只有主机名才进入 DNS 查询；是否属于本机在下方根据参数决定。
            var resolvedAddresses = Dns.GetHostAddresses(hostName);
        
            IPAddress? ipv6Address = null;
            PooledSet<IPAddress>? addresses = null;

            try
            {
                if (requireLocalAddress)
                {
                    // 收集本机地址用于精确匹配；内网地址并不天然属于本机。
                    addresses = HashSetPool<IPAddress>.Rent();

                    // 显式加入两种回环地址，避免依赖网卡枚举是否返回它们。
                    addresses.Add(IPAddress.Loopback);
                    addresses.Add(IPAddress.IPv6Loopback);

                    foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        foreach (var unicastAddress in networkInterface.GetIPProperties().UnicastAddresses)
                        {
                            addresses.Add(unicastAddress.Address);
                        }
                    }
                }

                foreach (var resolvedAddress in resolvedAddresses)
                {
                    // false 时集合为 null，接受任意 DNS 候选；true 时跳过不属于本机的候选。
                    if (addresses != null && !addresses.Contains(resolvedAddress))
                    {
                        continue;
                    }

                    // 找到合适的 IPv4 即返回；IPv6 暂存，继续寻找优先级更高的 IPv4。
                    if (resolvedAddress.AddressFamily == AddressFamily.InterNetwork)
                    {
                        return resolvedAddress;
                    }

                    if (resolvedAddress.AddressFamily == AddressFamily.InterNetworkV6 && ipv6Address == null)
                    {
                        ipv6Address = resolvedAddress;
                    }
                }
            }
            finally
            {
                // 即使提前返回或发生异常，也要归还从对象池租用的集合。
                if (addresses!=null)
                {
                    HashSetPool<IPAddress>.Return(addresses);
                }
            }
        
            if (ipv6Address != null)
            {
                return ipv6Address;
            }
        
            if (requireLocalAddress)
            {
                throw new InvalidOperationException(
                    $"Host '{host.ToString()}' resolved successfully, " +
                    "but none of its addresses belongs to this machine. " +
                    "A bind host must resolve to a local network interface.");
            }
        
            throw new SocketException((int)SocketError.HostNotFound);
        }
    }
}
