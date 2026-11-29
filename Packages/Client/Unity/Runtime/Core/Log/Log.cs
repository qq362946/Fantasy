using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Fantasy
{
    public static class Log
    {
        private static ILog _logCore = new UnityLog();

        /// <summary>
        /// 初始化Log系统
        /// </summary>
        /// <param name="log"></param>
        public static void Initialize(ILog log = null)
        {
            if (log == null)
            {
                _logCore = new UnityLog();
                return;
            }
        
            _logCore = log;
            _logCore.Initialize();
        }

        /// <summary>
        /// 记录跟踪级别的日志消息。
        /// </summary>
        /// <param name="msg">日志消息。</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Trace(string msg)
        {
            var st = new StackTrace(1, true);
            _logCore.Trace($"{msg}\n{st}");
        }

        /// <summary>
        /// 记录调试级别的日志消息。
        /// </summary>
        /// <param name="msg">日志消息。</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Debug(string msg)
        {
            _logCore.Debug(msg);
        }

        /// <summary>
        /// 记录信息级别的日志消息。
        /// </summary>
        /// <param name="msg">日志消息。</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Info(string msg)
        {
            _logCore.Info(msg);
        }

        /// <summary>
        /// 记录跟踪级别的日志消息，并附带调用栈信息。
        /// </summary>
        /// <param name="msg">日志消息。</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void TraceInfo(string msg)
        {
            var st = new StackTrace(1, true);
            _logCore.Trace($"{msg}\n{st}");
        }

        /// <summary>
        /// 记录警告级别的日志消息。
        /// </summary>
        /// <param name="msg">日志消息。</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Warning(string msg)
        {
            _logCore.Warning(msg);
        }

        /// <summary>
        /// 记录错误级别的日志消息，并附带调用栈信息。
        /// </summary>
        /// <param name="msg">日志消息。</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Error(string msg)
        {
            var st = new StackTrace(1, true);
            _logCore.Error($"{msg}\n{st}");
        }

        /// <summary>
        /// 记录异常的错误级别的日志消息，并附带调用栈信息。
        /// </summary>
        /// <param name="e">异常对象。</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Error(Exception e)
        {
            if (e.Data.Contains("StackTrace"))
            {
                _logCore.Error($"{e.Data["StackTrace"]}\n{e}");
                return;
            }

            var str = e.ToString();
            _logCore.Error(str);
        }

        /// <summary>
        /// 记录跟踪级别的格式化日志消息，并附带调用栈信息。
        /// </summary>
        /// <param name="message">日志消息模板。</param>
        /// <param name="args">格式化参数。</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Trace(string message, params object[] args)
        {
            var st = new StackTrace(1, true);
            _logCore.Trace($"{string.Format(message, args)}\n{st}");
        }

        /// <summary>
        /// 记录警告级别的格式化日志消息。
        /// </summary>
        /// <param name="message">日志消息模板。</param>
        /// <param name="args">格式化参数。</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Warning(string message, params object[] args)
        {
            _logCore.Warning(string.Format(message, args));
        }

        /// <summary>
        /// 记录信息级别的格式化日志消息。
        /// </summary>
        /// <param name="message">日志消息模板。</param>
        /// <param name="args">格式化参数。</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Info(string message, params object[] args)
        {
            _logCore.Info(string.Format(message, args));
        }

        /// <summary>
        /// 记录调试级别的格式化日志消息。
        /// </summary>
        /// <param name="message">日志消息模板。</param>
        /// <param name="args">格式化参数。</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Debug(string message, params object[] args)
        {
            _logCore.Debug(string.Format(message, args));
        }

        /// <summary>
        /// 记录错误级别的格式化日志消息，并附带调用栈信息。
        /// </summary>
        /// <param name="message">日志消息模板。</param>
        /// <param name="args">格式化参数。</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Error(string message, params object[] args)
        {
            var st = new StackTrace(1, true);
            var s = string.Format(message, args) + '\n' + st;
            _logCore.Error(s);
        }
    }
}
