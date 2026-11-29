namespace Fantasy
{
    /// <summary>
    /// 输出到 Unity Console 的日志，Unity 下的默认日志。Trace/Debug/Info 用 Debug.Log。
    /// </summary>
    public sealed class UnityLog : ILog
    {
        public void Initialize() { }

        public void Trace(string message) => UnityEngine.Debug.Log(message);
        public void Debug(string message) => UnityEngine.Debug.Log(message);
        public void Info(string message) => UnityEngine.Debug.Log(message);
        public void Warning(string message) => UnityEngine.Debug.LogWarning(message);
        public void Error(string message) => UnityEngine.Debug.LogError(message);

        public void Trace(string sceneName, string message) => Trace($"[{sceneName}] {message}");
        public void Debug(string sceneName, string message) => Debug($"[{sceneName}] {message}");
        public void Info(string sceneName, string message) => Info($"[{sceneName}] {message}");
        public void Warning(string sceneName, string message) => Warning($"[{sceneName}] {message}");
        public void Error(string sceneName, string message) => Error($"[{sceneName}] {message}");

        public void Trace(string message, params object[] args) => Trace(string.Format(message, args));
        public void Debug(string message, params object[] args) => Debug(string.Format(message, args));
        public void Info(string message, params object[] args) => Info(string.Format(message, args));
        public void Warning(string message, params object[] args) => Warning(string.Format(message, args));
        public void Error(string message, params object[] args) => Error(string.Format(message, args));

        public void Trace(string sceneName, string message, params object[] args) => Trace(sceneName, string.Format(message, args));
        public void Debug(string sceneName, string message, params object[] args) => Debug(sceneName, string.Format(message, args));
        public void Info(string sceneName, string message, params object[] args) => Info(sceneName, string.Format(message, args));
        public void Warning(string sceneName, string message, params object[] args) => Warning(sceneName, string.Format(message, args));
        public void Error(string sceneName, string message, params object[] args) => Error(sceneName, string.Format(message, args));
    }
}
