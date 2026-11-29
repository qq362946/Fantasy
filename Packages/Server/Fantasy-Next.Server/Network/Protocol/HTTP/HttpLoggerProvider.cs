using Microsoft.Extensions.Logging;
// ReSharper disable CheckNamespace

namespace Fantasy.Network.HTTP;

/// <summary>
/// 把 ASP.NET Core 的警告和错误转到 Fantasy 的日志，比如控制器里没捕获的异常、Kestrel 的错误。
/// 级别由 HTTPServerNetwork 里的 SetMinimumLevel(Warning) 控制。
/// </summary>
internal sealed class HttpLoggerProvider : ILoggerProvider
{
    private static readonly HttpLogger Logger = new HttpLogger();

    public ILogger CreateLogger(string categoryName) => Logger;

    public void Dispose() { }

    private sealed class HttpLogger : ILogger
    {
        public IDisposable BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var message = exception == null ? formatter(state, null) : $"{formatter(state, exception)}\n{exception}";

            if (logLevel >= LogLevel.Error)
            {
                Fantasy.Log.Error($"[HTTP] {message}");
            }
            else
            {
                Fantasy.Log.Warning($"[HTTP] {message}");
            }
        }
    }
}
